using UnityEngine;

namespace SpaceCasino.Rendering
{
    [CreateAssetMenu(menuName = "SpaceCasino/描画/画面効果比較")]
    public sealed class ScreenEffectsProfile : ScriptableObject
    {
        public bool Chromatic, DepthOfField, Fog;
        public bool Dirt = true, Rim = true;
        public bool OverrideAo;
        public bool AmbientOcclusion = true;
        [Range(0, 2)] public float AoIntensity = .9f;
        [Range(.05f, 2)] public float AoRadius = .5f;
        [Range(0, 20)] public float ChromaticPixels = .6f;
        [Range(0, 4)] public float BlurPixels = 1.5f;
        [Min(.1f)] public float FocusMargin = 1f;
        [Min(.1f)] public float FocusFade = 8f;
        [Range(0, 1)] public float DirtIntensity = .4f;
        public Texture2D DirtTexture;
        public Color FogColor = new Color(.38f, .44f, .48f);
        [Min(.1f)] public float FogDistance = 12f;
        [Range(0, 1)] public float FogOpacity = .94f;
        [Range(0, .5f)] public float RimIntensity = .4f;
        [Range(1, 8)] public float RimPower = 2f;
        public Color RimColor = new Color(.6f, .75f, .85f);
    }
}
