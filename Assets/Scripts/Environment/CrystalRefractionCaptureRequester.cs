using UnityEngine;

// 名前空間は EnvScatterRenderer / EnvScatterFieldSO と同じ SpaceCasino.PlanetEnvironment に揃える。
// SpaceCasino.Environment を新設すると、SpaceCasino.Network の SteamBootstrap が使う
// System.Environment がこの名前空間に隠されて CS0234 になる
namespace SpaceCasino.PlanetEnvironment
{
    /// <summary>
    /// クリスタルの屈折が使う自前キャプチャ（_CasinoSeaOpaqueColor）を要求する。
    ///
    /// CasinoPlanetSeaCaptureFeature は要求カウンタが 0 の間キャプチャパスを
    /// 丸ごとスキップするため、海が無効な状況ではクリスタルの屈折が消えてしまう。
    /// クリスタルを描くシーンのルートに1個だけ置いて、生存中だけ要求を立てる。
    /// </summary>
    // ExecuteAlways が無いと Edit Mode で OnEnable が呼ばれず、Scene ビューでキャプチャが
    // 走らないためクリスタルが屈折なしのフォールバックで描かれてしまい、
    // マテリアル調整ができなくなる。海の CasinoPlanetSeaFFTSimulation と同じ扱いに揃える
    [ExecuteAlways]
    [DisallowMultipleComponent]
    [AddComponentMenu("SpaceCasino/Environment/Crystal Refraction Capture Requester")]
    public sealed class CrystalRefractionCaptureRequester : MonoBehaviour
    {
        private bool m_Requested;

        private void OnEnable()
        {
            if (m_Requested)
            {
                return;
            }

            CasinoPlanetSeaCaptureFeature.AddRequester();
            m_Requested = true;
        }

        private void OnDisable()
        {
            if (!m_Requested)
            {
                return;
            }

            CasinoPlanetSeaCaptureFeature.RemoveRequester();
            m_Requested = false;
        }
    }
}
