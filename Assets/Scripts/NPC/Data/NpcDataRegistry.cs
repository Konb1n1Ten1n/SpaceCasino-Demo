using System;
using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC個体データを永続管理するシングルトン。
    /// DontDestroyOnLoad によりシーンをまたいでデータを保持する。
    /// セーブ/ロードは <see cref="INpcSaveHandler"/> を通じて行う。
    /// </summary>
    public class NpcDataRegistry : MonoBehaviour
    {
        private static NpcDataRegistry _instance;
        public static NpcDataRegistry Instance => _instance;

        /// <summary>NpcId → 個体データ</summary>
        private Dictionary<string, NpcRuntimeData> _registry = new Dictionary<string, NpcRuntimeData>();

        private INpcSaveHandler _saveHandler;

        /// <summary>個体データが変更された際に発火するイベント（SaveManager アダプタが購読する）</summary>
        public event Action<IReadOnlyDictionary<string, NpcRuntimeData>> OnDataChanged;

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }

        // ---------------------------------------------------------------
        // セーブハンドラ登録
        // ---------------------------------------------------------------

        /// <summary>
        /// セーブシステムとの接続口。
        /// SaveManager 側のアダプタが起動時に呼び出して登録する。
        /// </summary>
        public void SetSaveHandler(INpcSaveHandler handler)
        {
            _saveHandler = handler;
            Load();
        }

        // ---------------------------------------------------------------
        // データアクセス
        // ---------------------------------------------------------------

        /// <summary>指定 npcId の個体データを取得する（なければ新規作成）</summary>
        public NpcRuntimeData GetOrCreate(string npcId)
        {
            if (!_registry.TryGetValue(npcId, out var data))
            {
                data = new NpcRuntimeData(npcId);
                _registry[npcId] = data;
            }
            return data;
        }

        /// <summary>指定 npcId が捕獲済み（疲労状態）かどうかを返す</summary>
        public bool IsTired(string npcId)
        {
            return _registry.TryGetValue(npcId, out var data) && data.IsTired;
        }

        public bool HasWorkingStaff(string npcId) =>
            _registry.TryGetValue(npcId, out var data) && data.IsTired && !data.IsLifespanExpired;

        /// <summary>指定 npcId をワールド出現済みとして記録する</summary>
        public void RegisterAppearance(string npcId)
        {
            if (string.IsNullOrEmpty(npcId)) return;

            var data = GetOrCreate(npcId);
            if (data.HasAppeared) return;

            data.HasAppeared = true;
            NotifyChanged();
        }

        // ---------------------------------------------------------------
        // 捕獲の記録
        // ---------------------------------------------------------------

        /// <summary>
        /// 捕獲を記録する。
        /// 捕獲回数をインクリメントし、捕獲時刻を記録する。
        /// <paramref name="npcDataSO"/> が指定された場合は NpcDataSO の範囲設定を用いて採掘個体値を確定する。
        /// <paramref name="crimeTextData"/> が指定された場合は罪状インデックスをランダムに決定する。
        /// </summary>
        public void RegisterCapture(string npcId, NpcDataSO npcDataSO = null, CrimeTextDataSO crimeTextData = null,
            bool updateNaturalSpawnCooldown = true)
        {
            var data = GetOrCreate(npcId);
            data.HasAppeared = true;
            data.CaptureCount++;
            EnsureStaffNumbers();
            // 故郷からの参加はホームの自然出現の冷却時刻を変更しない。
            if (updateNaturalSpawnCooldown)
                data.CaptureTimestampUtc = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            SaveManager.Instance?.RecordStoryCaptureTime();

            if (npcDataSO != null)
            {
                // 非均一分布で個体値をランダム決定（二乗分布で低め寄り）
                float t = UnityEngine.Random.value;
                t = t * t;

                data.MiningChip = Mathf.RoundToInt(Mathf.Lerp(npcDataSO.MinChip, npcDataSO.MaxChip, t));
                data.MiningDurationSec = Mathf.RoundToInt(Mathf.Lerp(npcDataSO.MinDurationSec, npcDataSO.MaxDurationSec, t));

                long minLifespan = npcDataSO.GetMinLifespanSec();
                long maxLifespan = npcDataSO.GetMaxLifespanSec();
                data.LifespanSec = minLifespan + (long)((maxLifespan - minLifespan) * t);

                // 稼働累計はリセット（再捕獲時に寿命が更新される）
                data.TotalWorkedSec = 0L;
                data.MiningStartTimestampUtc = -1L;

                // crimeTextData が明示指定されていない場合は NpcDataSO からフォールバック
                if (crimeTextData == null)
                    crimeTextData = npcDataSO.CrimeTextData;
            }

            // 罪状は未設定（-1）の場合のみ確定する（再捕獲で上書きしない）
            if (data.CrimeTextIndex < 0 && crimeTextData != null)
            {
                data.CrimeTextIndex = crimeTextData.GetRandomIndex();
            }

            SpaceCasino.UI.TutorialFlow.Captured(data);
            NotifyChanged();
        }

        // ---------------------------------------------------------------
        // セーブ / ロード
        // ---------------------------------------------------------------

        /// <summary>現在の全データをセーブハンドラへ書き込む</summary>
        public void Save()
        {
            _saveHandler?.SaveNpcDataAll(_registry);
        }

        /// <summary>セーブハンドラからデータを読み込み、レジストリに反映する</summary>
        public void Load()
        {
            if (_saveHandler == null) return;
            var loaded = _saveHandler.LoadNpcDataAll();
            if (loaded != null)
            {
                _registry = loaded;

                // マイグレーション：古いセーブで CaptureTimestampUtc が 0 かつ CaptureCount == 0 の場合、-1L に補正
                foreach (var pair in _registry)
                {
                    if (pair.Value.CaptureTimestampUtc == 0L && pair.Value.CaptureCount == 0)
                    {
                        pair.Value.CaptureTimestampUtc = -1L;
                    }

                    if (pair.Value.CaptureCount > 0 || pair.Value.CaptureTimestampUtc >= 0L)
                    {
                        pair.Value.HasAppeared = true;
                    }
                }
                EnsureStaffNumbers();
            }
        }

        void EnsureStaffNumbers()
        {
            int next = 1;
            foreach (var staff in _registry.Values)
                if (staff != null) next = Math.Max(next, staff.StaffRegistrationNumber + 1);
            var ids = new List<string>(_registry.Keys);
            ids.Sort(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                var staff = _registry[id];
                if (staff != null && staff.CaptureCount > 0 && staff.StaffRegistrationNumber <= 0)
                    staff.StaffRegistrationNumber = next++;
            }
        }

        /// <summary>全データを読み取り専用で返す（SaveManager からの書き込み用）</summary>
        public IReadOnlyDictionary<string, NpcRuntimeData> GetAllData() => _registry;

        /// <summary>
        /// 全種族の捕獲累計の合計＝プレイヤーが「いいよ！」と答えた総回数。
        ///
        /// ⚠️ 名前と形を変えないこと。Docs/NpcIndividualModel_Instruction.md が
        ///    同じ計算・同じ用途のプロパティを同じクラスに足すと定めており、
        ///    どちらが先に実装されても2本目が生えないよう名前を揃えてある。
        /// ⚠️ 個体単位化のあともこの合算値は残すこと（原稿 STORY_S3_NPC_R04 と
        ///    Story_Setting.md §9-A が「あなたは◯回、いいよ！と答えた」で要求している）。
        /// </summary>
        public int TotalCaptureCount
        {
            get
            {
                int total = 0;
                foreach (var pair in _registry)
                {
                    if (pair.Value == null) continue;
                    total += pair.Value.CaptureCount;
                }
                return total;
            }
        }

        private void NotifyChanged()
        {
            OnDataChanged?.Invoke(_registry);
            Save();
        }
    }
}
