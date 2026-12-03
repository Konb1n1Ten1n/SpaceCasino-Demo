using System.Collections.Generic;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>成長段階から導かれる各パラメータ。</summary>
    public struct HomePlanetGrowthState
    {
        public int StageIndex;
        public float StageProgress;
        public float LakeFillRatio;
        public float VegetationMultiplier;
        public float Greenness;
        public int GreenPoints;
        // 保存データではなく、ホストが表示中の一時植生を受信側で区別するための状態。
        public bool IsDebugOverride;
    }

    /// <summary>
    /// 緑化ポイントの総量から惑星の成長状態を導く。
    /// ここで返す値は湖の水面・雑草・マテリアルの色だけに使う。
    /// NPC出現条件が使う建築ポイントとは別系統であることに注意。
    /// </summary>
    public static class HomePlanetGrowth
    {
        private const float DefaultLakeFillRatio = 0.30f;
        private const float DefaultVegetationMultiplier = 1f;
        private const float DefaultGreenness = 0f;

        private static bool _hasWarnedArrayLengthMismatch;

        /// <summary>
        /// 緑化ポイントと「これまでの最高到達段階」から現在の成長状態を求める。
        /// 緑化は不可逆なので、建築物を撤去してポイントが減っても minStageIndex より下がらない。
        /// </summary>
        public static HomePlanetGrowthState Evaluate(
            int greenPoints, HomePlanetTerrainProfileSO profile, int minStageIndex)
        {
            HomePlanetGrowthState state = Evaluate(greenPoints, profile);

            // 成長が無効なプロファイルは常に段階0を返す。ここでクランプすると
            // 「成長オフなのに緑になる」矛盾が起きるため、そのまま返す。
            if (profile == null || !profile.EnableGrowth)
            {
                return state;
            }

            if (state.StageIndex >= minStageIndex)
            {
                return state;
            }

            // 最高到達段階まで引き上げる。引き上げた段階では、次の段階への進捗は 0 とみなす。
            // （ポイントが減っているのに補間で先の段階の色が乗ると、撤去のたびに見た目が揺れるため）
            int clampedStage = ResolveClampedStageIndex(profile, minStageIndex);
            return ApplyDemoStageCap(new HomePlanetGrowthState
            {
                StageIndex = clampedStage,
                StageProgress = 0f,
                LakeFillRatio = ReadOrDefault(profile?.GrowthLakeFillRatios, clampedStage, state.LakeFillRatio),
                VegetationMultiplier = ReadOrDefault(
                    profile?.GrowthVegetationMultipliers, clampedStage, state.VegetationMultiplier),
                Greenness = ReadOrDefault(profile?.GrowthGreenness, clampedStage, state.Greenness),
                GreenPoints = greenPoints
            }, profile);
        }

        /// <summary>
        /// 体験版の緑化段階上限を適用する。Playtest・製品版では素通しする。
        ///
        /// ⚠️ 段階番号を丸めるだけでは足りない。上限段階に届いた状態は
        ///    「次の段階への進捗」を持っており、補間が有効だと湖の水位も緑みも
        ///    上限より先の値へじわじわ寄っていく。進捗を 0 に落として凍結すること。
        ///    緑化ポイントも上限段階のしきい値で止め、上限より先の蓄積を見せない。
        /// </summary>
        private static HomePlanetGrowthState ApplyDemoStageCap(
            HomePlanetGrowthState state, HomePlanetTerrainProfileSO profile)
        {
            int cap = DemoBuild.MaxGrowthStageIndex;
            if (cap < 0 || state.StageIndex < cap)
            {
                return state;
            }

            int cappedStage = DemoBuild.ClampGrowthStageIndex(state.StageIndex);
            return new HomePlanetGrowthState
            {
                StageIndex = cappedStage,
                StageProgress = 0f,
                LakeFillRatio = ReadOrDefault(
                    profile?.GrowthLakeFillRatios, cappedStage, state.LakeFillRatio),
                VegetationMultiplier = ReadOrDefault(
                    profile?.GrowthVegetationMultipliers, cappedStage, state.VegetationMultiplier),
                Greenness = ReadOrDefault(profile?.GrowthGreenness, cappedStage, state.Greenness),
                GreenPoints = ClampGreenPointsToStage(state.GreenPoints, profile, cappedStage)
            };
        }

        /// <summary>指定段階のしきい値で緑化ポイントを頭打ちにする。しきい値が読めなければ素通し。</summary>
        private static int ClampGreenPointsToStage(
            int greenPoints, HomePlanetTerrainProfileSO profile, int stageIndex)
        {
            IReadOnlyList<int> thresholds = profile?.GrowthThresholds;
            if (thresholds == null || stageIndex < 0 || stageIndex >= thresholds.Count)
            {
                return greenPoints;
            }

            return Mathf.Min(greenPoints, thresholds[stageIndex]);
        }

        /// <summary>最高到達段階を、プロファイルが持つ段階数の範囲へ収める。</summary>
        private static int ResolveClampedStageIndex(HomePlanetTerrainProfileSO profile, int minStageIndex)
        {
            if (profile == null) return 0;

            int usableCount = Mathf.Min(
                profile.GrowthThresholds.Count,
                profile.GrowthLakeFillRatios.Count,
                profile.GrowthVegetationMultipliers.Count,
                profile.GrowthGreenness.Count);
            if (usableCount <= 0) return 0;

            return Mathf.Clamp(minStageIndex, 0, usableCount - 1);
        }

        private static float ReadOrDefault(IReadOnlyList<float> values, int index, float fallback)
        {
            if (values == null || index < 0 || index >= values.Count) return fallback;
            return values[index];
        }

        /// <summary>緑化ポイントから現在の成長状態を求める。</summary>
        public static HomePlanetGrowthState Evaluate(int greenPoints, HomePlanetTerrainProfileSO profile)
        {
            return ApplyDemoStageCap(EvaluateCore(greenPoints, profile), profile);
        }

        /// <summary>
        /// 緑化ポイントから成長状態を導く本体。体験版の上限はここでは見ない。
        /// 呼び出し側（<see cref="Evaluate(int, HomePlanetTerrainProfileSO)"/>）が
        /// <see cref="ApplyDemoStageCap"/> を通すこと。
        /// </summary>
        private static HomePlanetGrowthState EvaluateCore(
            int greenPoints, HomePlanetTerrainProfileSO profile)
        {
            if (profile == null)
            {
                return CreateStageZeroState(greenPoints, DefaultLakeFillRatio,
                    DefaultVegetationMultiplier, DefaultGreenness);
            }

            IReadOnlyList<int> thresholds = profile.GrowthThresholds;
            IReadOnlyList<float> lakeFillRatios = profile.GrowthLakeFillRatios;
            IReadOnlyList<float> vegetationMultipliers = profile.GrowthVegetationMultipliers;
            IReadOnlyList<float> greennessValues = profile.GrowthGreenness;
            int usableCount = Mathf.Min(thresholds.Count, lakeFillRatios.Count,
                vegetationMultipliers.Count, greennessValues.Count);

            bool hasLengthMismatch = thresholds.Count != lakeFillRatios.Count
                || thresholds.Count != vegetationMultipliers.Count
                || thresholds.Count != greennessValues.Count;
            if (hasLengthMismatch && !_hasWarnedArrayLengthMismatch)
            {
                _hasWarnedArrayLengthMismatch = true;
                Debug.LogWarning("ホーム惑星の成長設定配列の要素数が一致しないため、最短の配列に合わせて評価します。");
            }

            if (usableCount <= 0)
            {
                return CreateStageZeroState(greenPoints, profile.LakeFillRatio,
                    DefaultVegetationMultiplier, DefaultGreenness);
            }

            if (!profile.EnableGrowth)
            {
                return CreateStageZeroState(greenPoints, profile.LakeFillRatio,
                    DefaultVegetationMultiplier, DefaultGreenness);
            }

            int stageIndex = 0;
            for (int i = 1; i < usableCount; i++)
            {
                if (greenPoints < thresholds[i])
                {
                    break;
                }

                stageIndex = i;
            }

            float progress = 0f;
            int nextStageIndex = stageIndex;
            if (profile.GrowthInterpolate && stageIndex < usableCount - 1)
            {
                nextStageIndex = stageIndex + 1;
                int interval = thresholds[nextStageIndex] - thresholds[stageIndex];
                if (interval > 0)
                {
                    progress = Mathf.Clamp01(
                        (greenPoints - thresholds[stageIndex]) / (float)interval);
                }
            }

            return new HomePlanetGrowthState
            {
                StageIndex = stageIndex,
                StageProgress = progress,
                LakeFillRatio = Mathf.Lerp(lakeFillRatios[stageIndex], lakeFillRatios[nextStageIndex], progress),
                VegetationMultiplier = Mathf.Lerp(
                    vegetationMultipliers[stageIndex], vegetationMultipliers[nextStageIndex], progress),
                Greenness = Mathf.Lerp(greennessValues[stageIndex], greennessValues[nextStageIndex], progress),
                GreenPoints = greenPoints
            };
        }

        private static HomePlanetGrowthState CreateStageZeroState(
            int greenPoints, float lakeFillRatio, float vegetationMultiplier, float greenness)
        {
            return new HomePlanetGrowthState
            {
                StageIndex = 0,
                StageProgress = 0f,
                LakeFillRatio = lakeFillRatio,
                VegetationMultiplier = vegetationMultiplier,
                Greenness = greenness,
                GreenPoints = greenPoints
            };
        }
    }
}
