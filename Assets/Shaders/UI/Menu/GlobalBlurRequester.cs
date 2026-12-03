using UnityEngine;

/// <summary>
/// _GlobalUIBlurTexture（KawaseBlurRenderFeature の出力）を使用するUI要素に付けるマーカー。
/// このコンポーネントが1つも有効でない間、KawaseBlurRenderFeature はブラーパスの発行を
/// 丸ごとスキップし、GPU負荷（ダウンサンプル+ブラー反復×カメラ数）を節約する。
/// mat_GlobalBlurApplier を使用する Image と同じ GameObject にアタッチすること。
/// 対象UIが非表示になるときは GameObject の SetActive(false) で隠すこと
/// （CanvasGroup.alpha = 0 だけでは OnDisable が呼ばれず、スキップが効かない）。
/// </summary>
[DisallowMultipleComponent]
public sealed class GlobalBlurRequester : MonoBehaviour
{
    void OnEnable()
    {
        KawaseBlurRenderFeature.AddRequester();
    }

    void OnDisable()
    {
        KawaseBlurRenderFeature.RemoveRequester();
    }
}
