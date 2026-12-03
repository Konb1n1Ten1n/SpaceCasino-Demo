using UnityEngine;

/// <summary>
/// カジノゲームUIプレハブのルートに付与する参照バンドル。
/// UIcanvasCtrl が起動時に GetComponentsInChildren で収集し、
/// 自身の未設定セクションへ取り込む（BindCasinoGameUi 参照）。
/// 各プレハブは自分が内包するセクションのみ設定し、他は未設定のままにする。
/// </summary>
public sealed class CasinoGameUiBundle : MonoBehaviour
{
    [Tooltip("チンチロUIセット（Chinchiro_UI プレハブでのみ設定。EndNext系3参照は空のままにする）")]
    public UIcanvasCtrl.ChinchiroUI Chinchiro;

    [Tooltip("ルーレットUIセット（Roulette_UI プレハブでのみ設定）")]
    public UIcanvasCtrl.RouletteUI Roulette;

    [Tooltip("プレイカードUIセット（Porker プレハブでのみ設定）")]
    public UIcanvasCtrl.PlayCardUI PlayCard;
}
