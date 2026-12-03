using System;
using System.Collections.Generic;
using MessagePack;

namespace SpaceCasino.NPC
{
    /// <summary>
    /// NPC個体の永続的な実行時データ。
    /// セッションをまたいで <see cref="NpcDataRegistry"/> に保持される。
    /// </summary>
    [MessagePackObject]
    public class NpcRuntimeData
    {
        /// <summary>NpcDataSO.NpcId と一致する一意の識別子</summary>
        [Key(0)]
        public string NpcId { get; set; }

        /// <summary>累計捕獲回数</summary>
        [Key(1)]
        public int CaptureCount { get; set; }

        /// <summary>最後に捕獲された UTC タイムスタンプ（Unix秒）。-1 = 捕獲歴なし</summary>
        [Key(2)]
        public long CaptureTimestampUtc { get; set; } = -1L;

        // ── 採掘フィールド ──────────────────────────────────────────────

        /// <summary>捕獲時に確定した1回採掘あたりの獲得チップ数</summary>
        [Key(3)]
        public int MiningChip { get; set; }

        /// <summary>捕獲時に確定した1回採掘の所要時間（秒）</summary>
        [Key(4)]
        public int MiningDurationSec { get; set; }

        /// <summary>稼働限界の合計時間（秒）。0 = 未設定</summary>
        [Key(5)]
        public long LifespanSec { get; set; }

        /// <summary>採掘開始 UTC タイムスタンプ（Unix秒）。-1 = 採掘していない</summary>
        [Key(6)]
        public long MiningStartTimestampUtc { get; set; } = -1L;

        /// <summary>
        /// 採掘累計稼働時間（秒）。採掘停止のたびに加算し、稼働限界との比較に使う。
        /// </summary>
        [Key(7)]
        public long TotalWorkedSec { get; set; }

        /// <summary>
        /// <see cref="CrimeTextDataSO"/> のエントリインデックス。-1 = 未設定
        /// </summary>
        [Key(8)]
        public int CrimeTextIndex { get; set; } = -1;

        /// <summary>一度でも出現条件を満たしてワールド上のNPCとして解放されたかどうか</summary>
        [Key(9)]
        public bool HasAppeared { get; set; }

        /// <summary>
        /// 現在ワールド上に生存している個体の色バリエーション一覧。
        /// リストの要素数＝生存体数。セーブ復元時にこの体数・色でスポーンし直す。
        /// </summary>
        [Key(10)]
        public List<NpcColorVariation> LiveInstanceColors { get; set; } = new List<NpcColorVariation>();

        /// <summary>現在のスタッフ記録の登録番号。個体IDとは異なり、再捕獲でも維持する。</summary>
        [Key(11)] public int StaffRegistrationNumber { get; set; }

        /// <summary>初回だけ短縮する採掘の秒数。完了時に0へ戻す。</summary>
        [Key(12)] public int TutorialMiningSeconds { get; set; }
        [Key(13)] public long TutorialMiningPausedUtc { get; set; } = -1;

        /// <summary>1回以上捕獲されている（疲労状態）かどうか</summary>
        [IgnoreMember]
        public bool IsTired => CaptureCount > 0;

        /// <summary>現在採掘中かどうか</summary>
        [IgnoreMember]
        public bool IsMining => MiningStartTimestampUtc >= 0L;

        /// <summary>稼働限界を超えているかどうか</summary>
        [IgnoreMember]
        public bool IsLifespanExpired => LifespanSec > 0L && TotalWorkedSec >= LifespanSec;

        // MessagePack デシリアライズ用デフォルトコンストラクタ
        public NpcRuntimeData() { }

        public NpcRuntimeData(string npcId)
        {
            NpcId = npcId;
            CaptureCount = 0;
            CaptureTimestampUtc = -1L;
            HasAppeared = false;
        }
    }
}

