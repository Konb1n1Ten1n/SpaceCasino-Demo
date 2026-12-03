#ifndef SPACECASINO_LODCROSSFADE_SUPPORT_INCLUDED
#define SPACECASINO_LODCROSSFADE_SUPPORT_INCLUDED

// LODGroupのCrossFadeモード時に、LOD_FADE_CROSSFADEキーワードが有効な場合のみ
// URP標準のディザリング関数 LODFadeCrossFade() を利用可能にする。
// キーワード無効時は何もincludeしない(通常描画に影響を与えない)。
#if defined(LOD_FADE_CROSSFADE)
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/LODCrossFade.hlsl"
#endif

#endif
