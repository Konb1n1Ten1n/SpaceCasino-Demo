// 袋の二重壁用。照明はURP Complex Litの既存パスに任せ、深度書き込みを明示する。
// URP 17.4のComplexLit.shader / LitInput.hlslと同じ材質プロパティ契約を使う。
Shader "SpaceCasino/Aliens/Bag Film"
{
    Properties
    {
        _WorkflowMode("WorkflowMode", Float) = 0
        [MainTexture] _BaseMap("Albedo", 2D) = "white" {}
        [MainColor] _BaseColor("Color", Color) = (1,1,1,1)
        _Cutoff("Alpha Cutoff", Range(0,1)) = 0.5
        _Smoothness("Smoothness", Range(0,1)) = 1
        _SmoothnessTextureChannel("Smoothness texture channel", Float) = 0
        _Metallic("Metallic", Range(0,1)) = 0
        _MetallicGlossMap("Metallic", 2D) = "white" {}
        _SpecColor("Specular", Color) = (0.028,0.028,0.028,1)
        _SpecGlossMap("Specular", 2D) = "white" {}
        [ToggleOff] _SpecularHighlights("Specular Highlights", Float) = 1
        [ToggleOff] _EnvironmentReflections("Environment Reflections", Float) = 1
        _BumpScale("Scale", Float) = 0.85
        _BumpMap("Normal Map", 2D) = "bump" {}
        _Parallax("Scale", Range(0.005,0.08)) = 0.005
        _ParallaxMap("Height Map", 2D) = "black" {}
        _OcclusionStrength("Strength", Range(0,1)) = 1
        _OcclusionMap("Occlusion", 2D) = "white" {}
        [HDR] _EmissionColor("Color", Color) = (0,0,0,1)
        _EmissionMap("Emission", 2D) = "white" {}
        _DetailMask("Detail Mask", 2D) = "white" {}
        _DetailAlbedoMapScale("Scale", Range(0,2)) = 1
        _DetailAlbedoMap("Detail Albedo x2", 2D) = "linearGrey" {}
        _DetailNormalMapScale("Scale", Range(0,2)) = 1
        [Normal] _DetailNormalMap("Normal Map", 2D) = "bump" {}
        [ToggleUI] _ClearCoat("Clear Coat", Float) = 1
        _ClearCoatMap("Clear Coat Map", 2D) = "white" {}
        _ClearCoatMask("Clear Coat Mask", Range(0,1)) = 1
        _ClearCoatSmoothness("Clear Coat Smoothness", Range(0,1)) = 1
        _Surface("__surface", Float) = 1
        _Blend("__mode", Float) = 1
        _Cull("__cull", Float) = 2
        [ToggleUI] _AlphaClip("__clip", Float) = 0
        [HideInInspector] _BlendOp("__blendop", Float) = 0
        [HideInInspector] _SrcBlend("__src", Float) = 1
        [HideInInspector] _DstBlend("__dst", Float) = 10
        [HideInInspector] _SrcBlendAlpha("__srcA", Float) = 1
        [HideInInspector] _DstBlendAlpha("__dstA", Float) = 10
        [HideInInspector] _ZWrite("__zw", Float) = 1
        // ForceEnabled=1。標準Inspectorの再検証時にも深度設定を保持する。
        _ZWriteControl("Depth Write", Float) = 1
        [HideInInspector] _BlendModePreserveSpecular("Preserve Specular", Float) = 1
        [HideInInspector] _AlphaToMask("__alphaToMask", Float) = 0
        [HideInInspector] _AddPrecomputedVelocity("Velocity", Float) = 0
        [HideInInspector] _XRMotionVectorsPass("XR Motion Vectors", Float) = 1
        [ToggleUI] _ReceiveShadows("Receive Shadows", Float) = 1
        _QueueOffset("Queue offset", Float) = 0
        [HideInInspector][NoScaleOffset] unity_Lightmaps("unity_Lightmaps", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_LightmapsInd("unity_LightmapsInd", 2DArray) = "" {}
        [HideInInspector][NoScaleOffset] unity_ShadowMasks("unity_ShadowMasks", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderType"="Transparent" "Queue"="Transparent" "RenderPipeline"="UniversalPipeline" "UniversalMaterialType"="ComplexLit" "IgnoreProjector"="True" }
        LOD 300
        UsePass "Universal Render Pipeline/Complex Lit/ForwardLit"
        UsePass "Universal Render Pipeline/Complex Lit/DepthOnly"
        UsePass "Universal Render Pipeline/Complex Lit/DepthNormalsOnly"
        // 幽霊袋のためShadowCasterは持たない。透過は屈折ではなく被覆率による近似。
    }
    FallBack "Hidden/Universal Render Pipeline/FallbackError"
    CustomEditor "UnityEditor.Rendering.Universal.ShaderGUI.LitShader"
}
