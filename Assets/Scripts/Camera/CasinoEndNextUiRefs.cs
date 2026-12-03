using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// 3DUIカメラリグ側にある「終了/再戦」UI（EndNextPanel）への参照を提供する。
/// リグのルート（3DUI Camera）に付与し、UIcanvasCtrl.BindCasinoGameUi が
/// ChinchiroUI の EndNext 系3参照を取り込むために使用する。
/// </summary>
public sealed class CasinoEndNextUiRefs : MonoBehaviour
{
    [Tooltip("PlayCardと共用する終了/再戦UIの親（EndNextPanel の RendererGroupAlpha）")]
    public RendererGroupAlpha EndNextParent;

    [Tooltip("もう一度遊ぶ操作を受け取る EventTrigger（NextButton）")]
    public EventTrigger ReplayTrigger;

    [Tooltip("終了操作を受け取る EventTrigger（EndButton）")]
    public EventTrigger ExitTrigger;
}
