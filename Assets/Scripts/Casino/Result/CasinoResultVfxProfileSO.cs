using UnityEngine;
using UnityEngine.VFX;

namespace SpaceCasino.Casino.Result
{
    /// <summary>リザルト演出の見た目パラメータをまとめたプロファイル。</summary>
    [CreateAssetMenu(
        fileName = "CasinoResultVfxProfile",
        menuName = "SpaceCasino/Casino/Result VFX Profile")]
    public class CasinoResultVfxProfileSO : ScriptableObject
    {
        [Header("VFXアセット")]
        [Tooltip("勝ち演出のVFX Graph")]
        public VisualEffectAsset WinVfx;
        [Tooltip("負け演出のVFX Graph")]
        public VisualEffectAsset LoseVfx;
        [Tooltip("引き分け演出のVFX Graph")]
        public VisualEffectAsset DrawVfx;

        [Header("尺")]
        [Tooltip("表示面のフェードイン秒数")]
        [Min(0.01f)] public float FadeInDuration = 0.15f;
        [Tooltip("演出の本編秒数（フェードを含まない）")]
        [Min(0.05f)] public float HoldDuration = 0.9f;
        [Tooltip("表示面のフェードアウト秒数")]
        [Min(0.01f)] public float FadeOutDuration = 0.15f;

        [Header("配色（レトロフューチャー：金黒血赤）")]
        [Tooltip("勝ちの基調色。HUD標準のアンバー")]
        public Color WinColor = new Color(1f, 0.706f, 0.369f, 1f);
        [Tooltip("負けの基調色。血赤")]
        public Color LoseColor = new Color(0.667f, 0.106f, 0.129f, 1f);
        [Tooltip("引き分けの基調色。減光したアンバー")]
        public Color DrawColor = new Color(0.549f, 0.451f, 0.325f, 1f);

        [Header("RenderTexture")]
        [Tooltip("VFX合成用RenderTextureの幅")]
        [Min(64)] public int RenderTextureWidth = 1024;
        [Tooltip("VFX合成用RenderTextureの高さ")]
        [Min(64)] public int RenderTextureHeight = 576;

        /// <summary>フェードを含めた総尺。</summary>
        public float TotalDuration => FadeInDuration + HoldDuration + FadeOutDuration;

        /// <summary>勝敗に対応するVFXアセットを返す。</summary>
        public VisualEffectAsset GetVfxAsset(CasinoResultOutcome outcome) => outcome switch
        {
            CasinoResultOutcome.Win => WinVfx,
            CasinoResultOutcome.Lose => LoseVfx,
            _ => DrawVfx,
        };

        /// <summary>勝敗に対応する基調色を返す。</summary>
        public Color GetBaseColor(CasinoResultOutcome outcome) => outcome switch
        {
            CasinoResultOutcome.Win => WinColor,
            CasinoResultOutcome.Lose => LoseColor,
            _ => DrawColor,
        };
    }
}
