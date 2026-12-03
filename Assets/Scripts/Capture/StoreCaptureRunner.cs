using System.Collections.Generic;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using SpaceCasino.PlanetEnvironment;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

namespace SpaceCasino.Capture
{
    /// <summary>
    /// ストア用アセットの自動撮影。Play Mode でのみ動く。
    ///
    /// Edit Mode で撮らないのは、地形が実行時生成で惑星半径が Edit Mode 30 / 実行時 50〜55.6 と
    /// 別物になるため。Edit Mode で撮ると製品と違う惑星が写る。
    ///
    /// 流れ:
    ///   1. 実行中の SaveManager から惑星シードと緑化ポイントの基準値を読む
    ///   2. 段階ごとの撮影用セーブを組み立て、撮影専用スロットへ書き出す
    ///   3. 1段階ずつロードし、地形の適用を待ってから全カメラプリセットで撮る
    ///   4. 元のスロットへ戻す
    /// </summary>
    public class StoreCaptureRunner : MonoBehaviour
    {
        [Header("参照")]
        [Tooltip("撮影設定。カメラプリセットと解像度を持つ。")]
        [SerializeField] private StoreCaptureProfileSO _captureProfile;

        [Tooltip("緑化段階のしきい値を持つ地形プロファイル。")]
        [SerializeField] private HomePlanetTerrainProfileSO _terrainProfile;

        [Tooltip("建築オブジェクトのマスタDB。Assets/SOdata/BuildObjectDataBase.asset。")]
        [SerializeField] private BuildObjectInventory _buildCatalogue;

        [Tooltip("緑化ポイントの算出設定。未設定なら既定値で計算する。")]
        [SerializeField] private GreenPointConfigSO _greenPointConfig;

        [Tooltip("街の設計図（TownPlan.svg.txt）。設定するとランダム配置ではなく設計図どおりに建てる。")]
        [SerializeField] private TextAsset _townPlan;

        [Header("撮影専用スロット")]
        [Tooltip("撮影用セーブを書き出すスロットの開始番号。通常プレイのスロット(0〜9)を絶対に踏まない値にすること。")]
        [SerializeField, Min(50)] private int _captureSlotBase = 90;

        [Header("街の中心")]
        [Tooltip("設置物を集める中心の緯度。カメラプリセットの注視点と揃えること。")]
        [SerializeField, Range(-90f, 90f)] private float _focusLatitude = 10f;

        [Tooltip("設置物を集める中心の経度。")]
        [SerializeField, Range(-180f, 180f)] private float _focusLongitude = 0f;

        /// <summary>撮影の進捗（0〜1）。Editor ウィンドウが読む。</summary>
        public float Progress { get; private set; }

        /// <summary>直近の状態メッセージ。Editor ウィンドウが読む。</summary>
        public string StatusMessage { get; private set; } = "待機中";

        /// <summary>撮影中か。</summary>
        public bool IsRunning { get; private set; }

        /// <summary>
        /// 撮影を実行する。Play Mode 中に呼ぶこと。
        /// </summary>
        public async UniTask RunAsync(CancellationToken token)
        {
            if (IsRunning)
            {
                Debug.LogWarning("[StoreCapture] すでに撮影中です。");
                return;
            }

            if (!Application.isPlaying)
            {
                Debug.LogError("[StoreCapture] Play Mode でのみ実行できます。Edit Mode の惑星は半径30で、製品と別物です。");
                return;
            }

            if (!TryResolveDependencies(out PlanetCtrl planet, out SaveManager saveManager, out string error))
            {
                Debug.LogError($"[StoreCapture] {error}");
                return;
            }

            // ⚠️ 副作用の前に検査する。セーブや撮影用スロットへの切り替えを済ませてから中止すると、
            //    finally が元スロットを読み直して惑星をまるごと再ロードするだけの時間が無駄になる。
            List<int> stages = ResolveStageIndices();
            if (!ValidateGrowthStageCap(stages))
            {
                StatusMessage = "緑化段階の上限が有効なため中止しました";
                return;
            }

            IsRunning = true;
            Progress = 0f;

            int originalSlot = -1;
            BuildObjectBrgRenderer brg = FindAnyObjectByType<BuildObjectBrgRenderer>();
            bool originalThinning = brg != null && brg.EnableHorizonThinning;

            try
            {
                // 撮影前に、いま遊んでいるセーブを保存しておく。
                // 撮影用スロットへ切り替えるため、保存し損ねると進行が失われる。
                // ⚠️ 保存できなかったら撮影を始めない。スロットを切り替えたあとでは取り返せない
                StatusMessage = "現在のセーブを保存中";
                if (!await saveManager.SaveAsync())
                {
                    Debug.LogError("[StoreCapture] 現在のセーブを保存できなかったため撮影を中止します。");
                    StatusMessage = "セーブに失敗したため中止しました";
                    return;
                }

                originalSlot = saveManager.GetCurrentSlot();

                uint planetSeed = saveManager.PlanetSeed;
                int baseline = saveManager.GreenPointBaseline;
                if (planetSeed == 0u)
                {
                    Debug.LogError("[StoreCapture] 惑星シードが未確定です。ホーム惑星のロードが終わってから実行してください。");
                    // ⚠️ 中止するときは必ず終了メッセージを立てる。立てないと finally が
                    //    途中経過（「現在のセーブを保存中」）を最終表示として書き戻し、
                    //    まだ動いているように見える。
                    StatusMessage = "惑星シードが未確定のため中止しました";
                    return;
                }

                if (brg != null && _captureProfile.DisableHorizonThinning)
                {
                    // 俯瞰で設置物が抜けた絵にならないよう、撮影中だけ間引きを止める。
                    brg.EnableHorizonThinning = false;
                }

                List<StoreOutputSize> outputSizes = _captureProfile.ResolveOutputSizes();
                string outputRoot = ResolveOutputFolder();
                Directory.CreateDirectory(outputRoot);

                int totalShots = stages.Count
                    * Mathf.Max(1, _captureProfile.Presets.Count)
                    * outputSizes.Count;
                int shotIndex = 0;
                int writtenShots = 0;

                for (int s = 0; s < stages.Count; s++)
                {
                    token.ThrowIfCancellationRequested();
                    int stage = stages[s];
                    int slot = _captureSlotBase + stage;

                    StatusMessage = $"段階{stage}: セーブを組み立て中";
                    int targetPoints = ResolveThreshold(stage);
                    SaveData built = StoreCaptureSaveBuilder.Build(
                        planetSeed, stage, targetPoints, baseline,
                        _buildCatalogue, _greenPointConfig, planet,
                        _focusLatitude, _focusLongitude);

                    // 設計図があるなら、ランダム配置を捨てて設計図どおりに建て直す。
                    // 段階・基準値・惑星シードは上で組んだものをそのまま使う。
                    if (_townPlan != null)
                    {
                        var plan = TownPlanPlacer.Parse(_townPlan.text);
                        built.PlacedObjects = TownPlanPlacer.Place(
                            plan, stage, planet, _buildCatalogue,
                            _focusLatitude, _focusLongitude, out int skipped);
                        Debug.Log(
                            $"[StoreCapture] 段階{stage}: 設計図から {built.PlacedObjects.Count} 個を配置" +
                            (skipped > 0 ? $"（配置判定で {skipped} 個を除外）" : "（除外なし）"));
                    }

                    SaveFileManager.Save(built, slot);

                    StatusMessage = $"段階{stage}: ロード中";
                    await saveManager.LoadAsync(slot);
                    await planet.WaitUntilTerrainAppliedAsync(token);

                    // ⚠️ 地形の適用を待つだけでは緑化が反映されない。
                    //    成長段階の評価は HomePlanetTerrainApplier.Start の1回と、
                    //    建築イベントのときにしか走らない。セーブを差し替えただけでは
                    //    前の段階の見た目が残る（段階4なのに地表が赤茶のままになる実測あり）。
                    //    撮影用セーブは惑星シードを引き継ぐので地形は作り直されず、
                    //    CurrentGrowthStage は前の段階を保ったまま次の段階へ上がる。
                    //    つまり段階1以降は毎回「段階アップ」になり、カットシーンが走る。
                    StatusMessage = $"段階{stage}: 緑化を適用中";
                    await ApplyGrowthStageAsync(stage, token);

                    // 地形適用の直後は BRG の行列がまだ流れていないことがある。
                    // BRG は Add した瞬間の行列をスナップショットする作りなので、
                    // ここで待たずに撮ると設置物が旧位置に写る。
                    await UniTask.DelayFrame(_captureProfile.SettleFrames, cancellationToken: token);

                    for (int p = 0; p < _captureProfile.Presets.Count; p++)
                    {
                        token.ThrowIfCancellationRequested();
                        StoreCameraPreset preset = _captureProfile.Presets[p];

                        for (int z = 0; z < outputSizes.Count; z++)
                        {
                            token.ThrowIfCancellationRequested();
                            StoreOutputSize size = outputSizes[z];

                            StatusMessage = $"段階{stage} / {preset.DisplayName} / {size.Id} を撮影中";
                            string fileName = SanitizeFileName(
                                $"stage{stage}_{preset.Id}_{size.Id}") + ".png";
                            if (CaptureOne(planet, preset, size, Path.Combine(outputRoot, fileName)))
                            {
                                writtenShots++;
                            }

                            shotIndex++;
                            Progress = totalShots > 0 ? shotIndex / (float)totalShots : 1f;
                            await UniTask.Yield(PlayerLoopTiming.Update, token);
                        }
                    }
                }

                // ⚠️ 予定枚数ではなく実際に書けた枚数を報告する。CaptureOne は失敗を
                //    Debug.LogError に留めて走行を続けるので、予定枚数を出すと
                //    1枚も書けていなくても「完了」に見える。
                StatusMessage = writtenShots == totalShots
                    ? $"完了: {writtenShots}枚 → {outputRoot}"
                    : $"完了（{totalShots - writtenShots}枚 失敗）: {writtenShots}/{totalShots}枚 → {outputRoot}";
                Debug.Log($"[StoreCapture] 撮影完了: {writtenShots}/{totalShots} 枚 → {outputRoot}");
            }
            catch (System.OperationCanceledException)
            {
                StatusMessage = "中断しました";
                Debug.LogWarning("[StoreCapture] 撮影を中断しました。");
            }
            catch (System.Exception e)
            {
                // 握り潰さずに投げ直す。ここで拾うのは表示を「途中経過のまま」にしないためだけ。
                StatusMessage = $"エラーで中止しました: {e.Message}";
                throw;
            }
            finally
            {
                // 間引き設定は必ず戻す。切りっぱなしだと通常プレイの負荷が跳ね上がる。
                if (brg != null) brg.EnableHorizonThinning = originalThinning;

                // ⚠️ 結果メッセージを退避してから復帰処理に入る。復帰の進捗で上書きすると、
                //    「何枚撮れたか」「なぜ中止したか」がウィンドウから消えて Console にしか残らない。
                string outcome = StatusMessage;

                if (originalSlot >= 0)
                {
                    StatusMessage = "元のセーブへ復帰中";
                    await saveManager.LoadAsync(originalSlot);
                }

                StatusMessage = outcome;
                IsRunning = false;
                Progress = 1f;
            }
        }

        /// <summary>
        /// 成長段階の再評価を促し、実際に適用されるまで待つ。
        /// RequestGrowthRefresh はデバウンス付きなので、待たずに撮ると前の段階の絵が写る。
        ///
        /// ⚠️ 段階番号の一致だけでは足りない。CurrentGrowthStage は見た目の遷移の「開始時」に
        ///    確定するが、地表の緑みは GrowthTransitionSeconds(2.5秒) の DOTween で、
        ///    水位は GrowthWaterFadeSeconds で、それぞれ後から追いつく。
        ///    しかも地形の作り直しで _Greenness は 0 に戻るため、番号だけ見て撮ると
        ///    どの段階もほぼ茶色の絵になる（2026-08-03 の出力25枚が実際にそうなっていた）。
        ///    見た目が落ち着くまで IsGrowthVisualSettled を待つこと。
        /// </summary>
        private async UniTask ApplyGrowthStageAsync(int stage, CancellationToken token)
        {
            HomePlanetTerrainApplier applier = FindAnyObjectByType<HomePlanetTerrainApplier>();
            if (applier == null)
            {
                Debug.LogWarning("[StoreCapture] HomePlanetTerrainApplier が見つからないため、緑化の適用を確認できません。");
                return;
            }

            applier.RequestGrowthRefresh();

            // デバウンス時間ぶん待ってから、段階が一致するまで待つ。
            float debounce = Mathf.Max(0f, _terrainProfile.GrowthRefreshDebounceSeconds);
            await UniTask.Delay(System.TimeSpan.FromSeconds(debounce + 0.2f), cancellationToken: token);

            const float StageTimeoutSeconds = 15f;
            float elapsed = 0f;
            while (applier.CurrentGrowthStage != stage && elapsed < StageTimeoutSeconds)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                elapsed += Time.unscaledDeltaTime;
            }

            if (applier.CurrentGrowthStage != stage)
            {
                Debug.LogWarning(
                    $"[StoreCapture] 段階{stage}の適用を確認できませんでした（現在 {applier.CurrentGrowthStage}）。" +
                    "前の段階の絵が写っている可能性があります。");
                return;
            }

            // ここからが見た目の遷移待ち。段階が一致した時点ではまだフェードが始まったばかり。
            StatusMessage = $"段階{stage}: 緑化の遷移が終わるのを待機中";
            float settleTimeout = _captureProfile.GrowthSettleTimeoutSeconds;
            float settleElapsed = 0f;
            while (!applier.IsGrowthVisualSettled && settleElapsed < settleTimeout)
            {
                await UniTask.Yield(PlayerLoopTiming.Update, token);
                settleElapsed += Time.unscaledDeltaTime;
            }

            if (!applier.IsGrowthVisualSettled)
            {
                Debug.LogWarning(
                    $"[StoreCapture] 段階{stage}: 緑化の遷移が{settleTimeout:F1}秒で終わりませんでした。" +
                    "フェード途中の絵が写っている可能性があります。");
            }
        }

        /// <summary>
        /// 体験版・プレイテスト版の緑化段階上限に引っかかっていないか確かめる。
        /// 上限が効いていると段階3・4を指定しても段階2の絵しか出ず、
        /// 「見た目が同じ画像が並ぶ」だけで撮影が終わってしまう。
        /// </summary>
        private static bool ValidateGrowthStageCap(List<int> stages)
        {
            int cap = DemoBuild.MaxGrowthStageIndex;
            if (cap < 0) return true;

            int highest = 0;
            for (int i = 0; i < stages.Count; i++)
            {
                highest = Mathf.Max(highest, stages[i]);
            }

            if (highest <= cap) return true;

            Debug.LogError(
                $"[StoreCapture] 緑化段階の上限({cap})が有効なため、段階{highest}は撮れません。" +
                "Tools/SpaceCasino/Build Mode/製品版に切り替え (Release) で製品版へ切り替えてから撮影してください。");
            return false;
        }

        /// <summary>必要な参照が揃っているか確かめる。</summary>
        private bool TryResolveDependencies(out PlanetCtrl planet, out SaveManager saveManager, out string error)
        {
            planet = null;
            saveManager = SaveManager.Instance;
            error = null;

            if (_captureProfile == null)
            {
                error = "撮影プロファイル(StoreCaptureProfileSO)が未設定です。";
                return false;
            }

            if (_captureProfile.Presets == null || _captureProfile.Presets.Count == 0)
            {
                error = "カメラプリセットが1件も登録されていません。";
                return false;
            }

            if (_terrainProfile == null)
            {
                error = "地形プロファイル(HomePlanetTerrainProfileSO)が未設定です。緑化段階のしきい値が読めません。";
                return false;
            }

            if (_buildCatalogue == null)
            {
                error = "建築オブジェクトのマスタDB(BuildObjectInventory)が未設定です。";
                return false;
            }

            if (saveManager == null)
            {
                error = "SaveManager が見つかりません。";
                return false;
            }

            planet = FindAnyObjectByType<PlanetCtrl>();
            if (planet == null)
            {
                error = "PlanetCtrl が見つかりません。ホーム惑星のシーンで実行してください。";
                return false;
            }

            if (_captureSlotBase < 50)
            {
                error = "撮影スロットの開始番号が小さすぎます。通常プレイのセーブを壊す恐れがあるため 50 以上にしてください。";
                return false;
            }

            return true;
        }

        /// <summary>撮影対象の段階を決める。プロファイルが空なら全段階。</summary>
        private List<int> ResolveStageIndices()
        {
            var stages = new List<int>();
            int stageCount = _terrainProfile.GrowthThresholds != null
                ? _terrainProfile.GrowthThresholds.Count
                : 0;

            if (_captureProfile.StageIndices != null && _captureProfile.StageIndices.Count > 0)
            {
                foreach (int stage in _captureProfile.StageIndices)
                {
                    if (stage >= 0 && stage < stageCount) stages.Add(stage);
                }
                if (stages.Count > 0) return stages;
            }

            for (int i = 0; i < stageCount; i++) stages.Add(i);
            return stages;
        }

        /// <summary>指定段階に必要な「自分で建てた分」の緑化ポイントを返す。</summary>
        private int ResolveThreshold(int stageIndex)
        {
            IReadOnlyList<int> thresholds = _terrainProfile.GrowthThresholds;
            if (thresholds == null || stageIndex < 0 || stageIndex >= thresholds.Count) return 0;
            return thresholds[stageIndex];
        }

        /// <summary>出力先をプロジェクト直下の絶対パスへ直す。</summary>
        private string ResolveOutputFolder()
        {
            // Application.dataPath は <project>/Assets を指すので、その親がプロジェクト直下。
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.Combine(projectRoot, _captureProfile.OutputFolder);
        }

        /// <summary>
        /// プリセット1件を、指定の解像度で撮る。
        /// 撮影用カメラの複製と書き出しは <see cref="StoreCaptureCamera"/> が持つ。
        /// </summary>
        private bool CaptureOne(
            PlanetCtrl planet, StoreCameraPreset preset, StoreOutputSize size, string outputPath)
        {
            Camera source = StoreCaptureCamera.ResolveSourceCamera();
            bool ok = StoreCaptureCamera.RenderToPng(
                source,
                cam => ApplyPreset(cam, planet, preset),
                size.Width,
                size.Height,
                outputPath,
                out string error);

            if (!ok)
            {
                Debug.LogError(
                    $"[StoreCapture] 撮影に失敗しました（{preset.Id} / {size.Id}）: {error}");
            }

            return ok;
        }

        /// <summary>
        /// ファイル名に使えない文字を落とす。
        /// プリセット名と出力サイズ名は Inspector の自由入力なので、そのまま連結すると
        /// 「16:9」のような値で NTFS の代替データストリームになり、例外も出ずにファイルが消える。
        /// </summary>
        private static string SanitizeFileName(string name)
        {
            var builder = new System.Text.StringBuilder(name.Length);
            char[] invalid = Path.GetInvalidFileNameChars();
            foreach (char c in name)
            {
                builder.Append(System.Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            }

            return builder.ToString();
        }

        /// <summary>プリセットの緯度経度・仰角・距離からカメラを配置する。</summary>
        private void ApplyPreset(Camera cam, PlanetCtrl planet, StoreCameraPreset preset)
        {
            Vector3 planetCenter = planet.transform.position;
            float radius = Mathf.Max(1f, planet.PlanetRadius);

            Vector3 targetDir = StoreCaptureSaveBuilder.LatLonToDirection(
                preset.TargetLatitude, preset.TargetLongitude);

            // 注視点が湖に沈む場所だと、手前が水で埋まった絵になる（段階4で実測）。
            // 最寄りの陸地へずらす。判定は「最大水位」基準なので結果は段階に依らず同じになり、
            // 段階違いを並べたときにアングルがずれない。
            HomePlanetTerrainApplier applier = FindAnyObjectByType<HomePlanetTerrainApplier>();
            if (applier != null)
            {
                targetDir = applier.FindDryWorldDirection(targetDir).normalized;
            }

            // 注視点は実際の地表へ落とす。起伏があるので球面上の理論値だと地面に埋まる。
            Vector3 surface = planet.GetNearestMeshVertex(planetCenter + targetDir * (radius * 1.25f));
            if (surface == Vector3.zero) surface = planetCenter + targetDir * radius;

            Vector3 up = (surface - planetCenter).normalized;
            Vector3 target = surface + up * preset.TargetHeightOffset;

            // 注視点を中心とした軌道上へカメラを置く。
            Vector3 east = Vector3.Cross(up, Vector3.up);
            if (east.sqrMagnitude < 0.001f) east = Vector3.Cross(up, Vector3.right);
            east.Normalize();
            Vector3 north = Vector3.Cross(east, up);

            float elevRad = preset.Elevation * Mathf.Deg2Rad;
            float azimRad = preset.Azimuth * Mathf.Deg2Rad;
            Vector3 offsetDir = (up * Mathf.Sin(elevRad)
                + (north * Mathf.Cos(azimRad) + east * Mathf.Sin(azimRad)) * Mathf.Cos(elevRad)).normalized;

            // 惑星全体を収める構図では、注視点を地表ではなく惑星の中心にする。
            // 地表の一点を見たまま遠ざかると、視線が惑星の縁を向いて画面外へずれる
            // （距離190で惑星が右下に見切れる実測あり）。
            Vector3 lookAt = preset.FrameWholePlanet ? planetCenter : target;
            Vector3 pivot = preset.FrameWholePlanet ? planetCenter : target;

            cam.transform.position = pivot + offsetDir * preset.Distance;
            cam.transform.rotation = Quaternion.LookRotation((lookAt - cam.transform.position).normalized, up);
            cam.fieldOfView = preset.FieldOfView;
            cam.nearClipPlane = preset.NearClip;
            cam.farClipPlane = preset.FarClip;
        }
    }
}
