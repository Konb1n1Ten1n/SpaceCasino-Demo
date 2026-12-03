using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// 家の屋内にある出口。屋内の惑星の子に置く。
///
/// インタラクトの検出は <c>UIcanvasCtrl.TryHandleHouseInteraction</c> が行い、
/// 押されると <see cref="HouseInteriorCtrl.ExitAsync"/> で屋外へ戻る。
/// 入口と違って確認は出さない（誤って外へ出ても、また入り直すだけで失うものが無い）。
///
/// ⚠️ コライダーはレイヤー BuildObject（16）に置くこと。屋内の床・ドームと同じ
///    HouseInterior レイヤーに置くと、検出のレイキャストが拾えない。
/// </summary>
[DisallowMultipleComponent]
public class HouseExit : MonoBehaviour, ICasinoInteractable
{
    [Header("インタラクト")]
    [SerializeField] private string m_InteractionPrompt = "外";

    // ---- ICasinoInteractable ----
    public GameObject Owner => gameObject;
    public string InteractionPrompt { get => m_InteractionPrompt; set => m_InteractionPrompt = value; }
    public UnityEvent InteractEvent { get; set; } = new UnityEvent();
    public UnityEvent ReleaseEvent { get; set; } = new UnityEvent();
}
