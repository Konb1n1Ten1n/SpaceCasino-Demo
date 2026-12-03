#ifndef SPACE_CASINO_SCREEN_EFFECTS_RIM
#define SPACE_CASINO_SCREEN_EFFECTS_RIM
float4 _ScreenEffectsRim, _ScreenEffectsRimColor;
half3 ScreenEffectsRim(float3 positionWS, half3 normalWS, half3 albedo)
{
    float edge=pow(saturate(1-dot(normalize(normalWS),GetWorldSpaceNormalizeViewDir(positionWS))),max(1,_ScreenEffectsRim.y));
    return albedo*_ScreenEffectsRimColor.rgb*edge*_ScreenEffectsRim.x;
}
#endif
