using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// ドローンステーション（家）の入口。建築オブジェクトのプレハブのルートに付ける。
///
/// インタラクトの検出とダイアログは <c>UIcanvasCtrl.TryHandleHouseInteraction</c> が行う。
/// ここは「入口である」という印と、プロンプト文言を持つだけに留める。
///
/// ⚠️ 検出のレイキャストはレイヤー BuildObject（16）だけを見る。ルートに付ければ
///    建築オブジェクトが元から持つ BoxCollider がそのまま当たり判定になるので、
///    入口用のコライダーを足さないこと。足すと配置の重なり判定にも影響する。
/// </summary>
[DisallowMultipleComponent]
public class HouseEntrance : MonoBehaviour, ICasinoInteractable
{
    [Header("インタラクト")]
    [SerializeField] private string m_InteractionPrompt = "家";

    // ---- ICasinoInteractable ----
    public GameObject Owner => gameObject;
    public string InteractionPrompt { get => m_InteractionPrompt; set => m_InteractionPrompt = value; }
    public UnityEvent InteractEvent { get; set; } = new UnityEvent();
    public UnityEvent ReleaseEvent { get; set; } = new UnityEvent();

    /// <summary>
    /// 屋外へ戻ってくるときの基準位置。入口そのものの位置を使う。
    /// </summary>
    public Vector3 ReturnStandPoint => transform.position;
}
