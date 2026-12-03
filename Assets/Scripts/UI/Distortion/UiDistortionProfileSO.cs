using UnityEngine;

namespace SpaceCasino.UI.Distortion
{
    /// <summary>UI をどれくらい歪ませるかの分類。全体の強さにこの分類の重みを掛けたものが実効値になる</summary>
    public enum UiDistortionKind
    {
        /// <summary>常設HUD。目視で分かる程度に留める</summary>
        Hud = 0,

        /// <summary>ダイアログ・パネル類。読ませる面積が広いので控えめ</summary>
        Dialog = 1,

        /// <summary>ミニマップ。一番強く歪ませる</summary>
        Minimap = 2,
    }

    /// <summary>
    /// UI の歪み設定。**Play Mode 中に Inspector で触ると即座に反映される。**
    ///
    /// 歪みの強さは常に一定で、惑星の緑化段階では変わらない（2026-08-16 の方針変更）。
    ///
    /// ⚠️ ScriptableObject なので、Play 中に変えた値は Play を抜けても残る（＝調整結果が保存される）。
    ///    「試しに動かしただけ」も残るので、戻したいときは Ctrl+Z か手で戻すこと。
    /// </summary>
    [CreateAssetMenu(fileName = "UiDistortionProfile", menuName = "SpaceCasino/UI Distortion Profile")]
    public class UiDistortionProfileSO : ScriptableObject
    {
        [Header("全体の強さ")]
        [Tooltip("歪みの強さ。惑星の緑化が進んでも弱まらず、常にこの値を使う")]
        [SerializeField, Range(0f, 2f)] float m_Strength = 1.3f;

        [Tooltip("強さが変わったときに移す秒数。0 なら即座に切り替わる")]
        [SerializeField, Range(0f, 5f)] float m_TransitionSeconds;

        [Header("種類ごとの重み")]
        [SerializeField, Range(0f, 2f)] float m_HudWeight = 0.35f;
        [SerializeField, Range(0f, 2f)] float m_DialogWeight = 0.2f;

        [Tooltip("ミニマップの重み。全体の強さと掛け算した結果が盤面のゆがみ量になる")]
        [SerializeField, Range(0f, 2f)] float m_MinimapWeight = 0.538f;

        [Header("トランスフォームの歪み（ミニマップ以外はこれだけ）")]
        [Tooltip("最大の傾き（度）")]
        [SerializeField, Range(0f, 15f)] float m_MaxRotationDegrees = 2.5f;

        [Tooltip("最大の伸縮（1 に対する増減）")]
        [SerializeField, Range(0f, 0.5f)] float m_MaxScaleDelta = 0.05f;

        [Tooltip("最大のずれ（px。1920x1080 基準）")]
        [SerializeField, Range(0f, 60f)] float m_MaxOffsetPixels = 7f;

        [Tooltip("揺れの速さ")]
        [SerializeField, Range(0.05f, 5f)] float m_NoiseSpeed = 0.6f;

        [Header("ミニマップ盤面の歪み（シェーダー）")]
        [SerializeField, Range(0f, 1f)] float m_MinimapBarrel = 0.22f;
        [SerializeField, Range(0f, 0.3f)] float m_MinimapWaveAmount = 0.03f;
        [SerializeField, Range(0.5f, 30f)] float m_MinimapWaveFrequency = 6f;
        [SerializeField, Range(0f, 0.2f)] float m_MinimapScanShift = 0.012f;
        [SerializeField, Range(2f, 120f)] float m_MinimapScanLines = 26f;
        [SerializeField, Range(0f, 5f)] float m_MinimapWarpSpeed = 1f;

        /// <summary>
        /// 歪みの強さ。緑化段階には依存しない。
        /// YAML 直編集などで範囲外の値が入っても効かないよう、Inspector の Range と同じ 0〜2 に丸める。
        /// ⚠️ 丸めるのはこの値だけで、実効値は種類ごとの重みと対象の倍率を掛けた後の値になる
        ///    （どちらも 1 を超えられるので、実効値が 2 を超えることはある）。
        /// </summary>
        public float Strength => Mathf.Clamp(m_Strength, 0f, 2f);

        public float TransitionSeconds => m_TransitionSeconds;
        public float MaxRotationDegrees => m_MaxRotationDegrees;
        public float MaxScaleDelta => m_MaxScaleDelta;
        public float MaxOffsetPixels => m_MaxOffsetPixels;
        public float NoiseSpeed => m_NoiseSpeed;
        public float MinimapWarpSpeed => m_MinimapWarpSpeed;

        /// <summary>種類ごとの重み</summary>
        public float GetWeight(UiDistortionKind kind)
        {
            switch (kind)
            {
                case UiDistortionKind.Minimap: return m_MinimapWeight;
                case UiDistortionKind.Dialog: return m_DialogWeight;
                default: return m_HudWeight;
            }
        }

        /// <summary>ミニマップ盤面に渡すゆがみパラメータ（強さを掛けた後の値）</summary>
        public UiDistortion.Params BuildMinimapParams(float strength, float time)
        {
            return new UiDistortion.Params
            {
                Barrel = m_MinimapBarrel * strength,
                WaveAmount = m_MinimapWaveAmount * strength,
                WaveFrequency = m_MinimapWaveFrequency,
                ScanShift = m_MinimapScanShift * strength,
                ScanLines = m_MinimapScanLines,
                Time = time * m_MinimapWarpSpeed
            };
        }
    }
}
