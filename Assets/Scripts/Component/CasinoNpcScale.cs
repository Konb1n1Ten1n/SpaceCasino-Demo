using UnityEngine;

/// <summary>
/// カジノの各ゲームモード（Chinchiro, PlayCard 等）が卓に生成するNPCの見た目の大きさを、
/// 惑星上を歩いているNPCと揃えるための共通処理です。
/// </summary>
public static class CasinoNpcScale
{
    /// <summary>
    /// NPCの実効スケール（lossyScale）を <paramref name="referenceScale"/> へ固定します。
    ///
    /// 揃わない原因は2つあり、どちらもここで打ち消します。
    /// ・卓の子として生成すると卓の縮尺（実測 0.108〜0.177）を継承して極端に小さくなる
    /// ・NPCプレハブごとに素の localScale が異なる（0.45 のものと 1.0 のものが混在している）
    /// </summary>
    public static void Apply(GameObject npcObject, float referenceScale)
    {
        if (npcObject == null || referenceScale <= 0f) return;

        if (npcObject.TryGetComponent<CasinoNpcPresentation>(out var presentation))
            referenceScale = presentation.WorldScale;

        Transform target = npcObject.transform;
        Vector3 parentScale = target.parent != null ? target.parent.lossyScale : Vector3.one;
        Vector3 local = target.localScale;

        // 親のスケールが0の軸は割れないので、その軸だけ現状維持にする
        target.localScale = new Vector3(
            Mathf.Approximately(parentScale.x, 0f) ? local.x : referenceScale / parentScale.x,
            Mathf.Approximately(parentScale.y, 0f) ? local.y : referenceScale / parentScale.y,
            Mathf.Approximately(parentScale.z, 0f) ? local.z : referenceScale / parentScale.z);
    }
}
