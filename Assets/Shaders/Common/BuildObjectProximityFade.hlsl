#ifndef SPACECASINO_BUILDOBJECT_PROXIMITY_FADE_INCLUDED
#define SPACECASINO_BUILDOBJECT_PROXIMITY_FADE_INCLUDED

// カメラが建築オブジェクト（主に木の樹冠）へ入り込んだとき、近くのピクセルを
// スクリーン空間ディザで抜いて視界を確保する。
//
// 値は Home_CameraMoveCtrl が Shader.SetGlobalVector("_BuildObjectProximityFade", ...) で駆動する。
//   x = 完全に消える距離(m) / y = 完全に見える距離(m) / z,w = 未使用
//   y <= x のときは完全に無効（カジノ惑星滞在中はこれで切っている）
//
// ⚠️ これをマテリアルのプロパティ（UnityPerMaterial）にしてはならない。
//    建築オブジェクトは BatchRendererGroup で描いており、後から足したマテリアル定数は
//    BRG のインスタンスデータ経路に載らず、シェーダー側では 0 のままになる。
//    実測で確認済み（far=500 という極端値にしても一切フェードしなかった）。
//    グローバル値なら BRG 経由でも確実に届く。
//
// ⚠️ 色パスだけでなく DepthOnly パスを持つシェーダーでは、そちらでも必ず同じ式で呼ぶこと。
//    片方だけだと深度だけ残り、背後の地形が深度テストで落ちて描かれなくなる。
float4 _BuildObjectProximityFade;

void ApplyBuildObjectProximityFade(float3 positionWS, float4 positionCS)
{
    float fadeNear = _BuildObjectProximityFade.x;
    float fadeFar  = _BuildObjectProximityFade.y;
    if (fadeFar <= fadeNear) return;

    float distanceToCamera = distance(positionWS, _WorldSpaceCameraPos);
    float visibility = saturate((distanceToCamera - fadeNear) / (fadeFar - fadeNear));
    if (visibility >= 1.0) return;

    // インターリーブド勾配ノイズ。テクスチャ不要で、カメラが動いてもちらつきにくい
    float noise = frac(52.9829189 * frac(dot(positionCS.xy, float2(0.06711056, 0.00583715))));
    clip(visibility - noise);
}

#endif
