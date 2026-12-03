using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace SpaceCasino.PlanetEnvironment.HomePlanet
{
    /// <summary>
    /// 緑化段階が上がったときに再生するカットシーンの引数。
    /// </summary>
    public readonly struct HomePlanetGrowthCutsceneContext
    {
        /// <summary>上がる前の段階。初回適用時は -1。</summary>
        public readonly int PreviousStage;

        /// <summary>到達した段階。</summary>
        public readonly int NewStage;

        /// <summary>波紋の起点となるワールド座標（最後に設置された建築物の位置）。</summary>
        public readonly Vector3 OriginWorldPosition;

        /// <summary>起点が有効かどうか。ロード直後など、設置を伴わない段階アップでは false。</summary>
        public readonly bool HasOrigin;

        public HomePlanetGrowthCutsceneContext(
            int previousStage, int newStage, Vector3 originWorldPosition, bool hasOrigin)
        {
            PreviousStage = previousStage;
            NewStage = newStage;
            OriginWorldPosition = originWorldPosition;
            HasOrigin = hasOrigin;
        }
    }

    /// <summary>
    /// 緑化段階アップのカットシーンを再生する担当。
    /// HomePlanetTerrainApplier は、この実装が見つかったときだけ見た目の適用を委譲する。
    /// 実装が無い場合は従来どおり即時適用される。
    /// </summary>
    public interface IHomePlanetGrowthCutscene
    {
        /// <summary>いま再生中かどうか。</summary>
        bool IsPlaying { get; }

        /// <summary>
        /// カットシーンを再生する。
        /// 実装側は、見た目を適用すべきタイミングで applyVisuals を必ず1回呼ぶこと。
        /// スキップされた場合も、抜ける前に必ず1回呼ぶ（呼ばないと世界が変化しないまま終わる）。
        /// </summary>
        /// <param name="context">段階と波紋の起点</param>
        /// <param name="applyVisuals">湖・草・緑みの適用を実行するコールバック</param>
        UniTask PlayAsync(
            HomePlanetGrowthCutsceneContext context,
            System.Action applyVisuals,
            CancellationToken cancellationToken);

        /// <summary>
        /// 到達済みなのに未受領のままの段階報酬を、演出なしでまとめて配る。
        ///
        /// 段階報酬はカットシーンの中でしか配られないため、カットシーンを通らずに
        /// 段階が確定する経路（ロード直後に段階が飛んでいる、演出をスキップした）では
        /// 報酬が永久に取り残される。その取りこぼしを回収する。
        ///
        /// ⚠️ カットシーンを再生する経路では呼んではならない。先に配ってしまうと
        ///    受領済み扱いになり、テロップの報酬カードが空になる。
        /// </summary>
        /// <param name="reachedStageIndex">到達している段階。0 からこの段階までを対象にする</param>
        void GrantPendingRewards(int reachedStageIndex);
    }
}
