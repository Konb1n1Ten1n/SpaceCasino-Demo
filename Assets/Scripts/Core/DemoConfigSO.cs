using UnityEngine;

/// <summary>
/// 体験版（DEMO_BUILD）の制限値設定。
/// Assets/Resources/DemoConfig.asset として配置し、DemoBuild.Config 経由で参照する。
/// 体験版かどうか自体はスクリプティングデファイン DEMO_BUILD で決まり、
/// 本SOは上限値・解放範囲の調整のみを担う（製品版ビルドでは一切参照されない）。
/// </summary>
[CreateAssetMenu(fileName = "DemoConfig", menuName = "SpaceCasino/DemoConfigSO")]
public class DemoConfigSO : ScriptableObject
{
    [Header("進行度上限")]
    [Tooltip("StarChip所持上限（0以下で無制限）")]
    public int MaxStarChip = 100000;

    // ⚠️ 上の MaxStarChip と 0 の意味が違う。あちらは「0以下＝無制限」だが、こちらの 0 は
    //    「段階0で固定＝緑化させない」という有効な設定値になる。無制限にしたいときは -1 を入れること。
    [Tooltip("ホーム惑星の緑化段階の上限。-1 で無制限（0 は『段階0で固定』であって無制限ではない）。" +
             "段階の意味は HomePlanetTerrainProfileSO の GrowthThresholds の添字と一致する")]
    public int MaxGrowthStageIndex = 2;

    [Header("プレイカード卓の解放設定（チンチロ・ブラックジャック・ルーレットは常時解放）")]
    [Tooltip("ポーカーを解放する")]
    public bool UnlockPoker = false;

    [Tooltip("バカラを解放する")]
    public bool UnlockBaccarat = false;
}
