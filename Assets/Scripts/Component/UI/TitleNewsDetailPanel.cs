using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Notice;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// ニュース記事の詳細ウィンドウ（タイトル画面中央に開くモーダル）。
///
/// 開くのは <see cref="TitleNoticePanel"/> の見出し行から。ESC / B ボタンで閉じる経路は
/// UIcanvasCtrl のキャンセル処理（TryCloseTitleNewsDetail）が受け持つ。
/// </summary>
public class TitleNewsDetailPanel : MonoBehaviour
{
    [SerializeField, Tooltip("モーダル全体の CanvasGroup。未設定ならこの GameObject から取得する")]
    CanvasGroup m_Group;

    [SerializeField, Tooltip("見出しの TMP")]
    TMP_Text m_TitleText;

    [SerializeField, Tooltip("配信日の TMP")]
    TMP_Text m_DateText;

    [SerializeField, Tooltip("本文の TMP")]
    TMP_Text m_BodyText;

    [SerializeField, Tooltip("本文のスクロール。開くたびに先頭へ戻す")]
    ScrollRect m_ScrollRect;

    [SerializeField, Tooltip("閉じるボタン")]
    Button m_CloseButton;

    [SerializeField, Tooltip("閉じるボタンのラベル TMP")]
    TMP_Text m_CloseButtonText;

    // ⚠️ この Button は必ず「暗幕専用の子」に付けること。このコンポーネントと同じ
    //    ルートに付けると、本文パネルのクリックが親へ伝播してここに当たり、
    //    記事を読もうとしただけで窓が閉じる。
    [SerializeField, Tooltip("背景の暗幕ボタン（暗幕専用の子に付ける）。押すと閉じる")]
    Button m_BackdropButton;

    [SerializeField, Tooltip("タイトルロゴの CanvasGroup。開いているあいだ隠す")]
    CanvasGroup m_TitleLogoGroup;

    [SerializeField, Min(0f), Tooltip("開閉のフェード秒数")]
    float m_FadeDuration = 0.15f;

    [SerializeField, Min(0f), Tooltip("ゲームパッド・方向キーで本文をスクロールする速さ（画面高に対する割合／秒）")]
    float m_PadScrollSpeed = 1.2f;

    /// <summary>開いているか。UIcanvasCtrl のナビゲーション・キャンセル判定が見る。</summary>
    public bool IsVisible { get; private set; }

    /// <summary>閉じるボタン。ゲームパッドのナビゲーション対象として UIcanvasCtrl が拾う。</summary>
    public Button CloseButton => m_CloseButton;

    /// <summary>閉じたときに通知する（見出しの既読表示を戻すため）。</summary>
    public event Action OnClosed;

    /// <summary>開く前に選ばれていたオブジェクト。閉じたら選択を戻す。</summary>
    GameObject m_SelectionBeforeOpen;

    void Awake()
    {
        if (m_Group == null) TryGetComponent(out m_Group);

        if (m_CloseButton != null)
            m_CloseButton.onClick.AddListener(Close);

        if (m_BackdropButton != null)
            m_BackdropButton.onClick.AddListener(Close);

        // ⚠️ ここで SetActive(false) してはいけない。シーン上で非アクティブに置いてあるので
        //    Awake が走るのは Open() の SetActive(true) の直後であり、そこで畳むと
        //    開いた瞬間に閉じることになる。透明・非操作にするところまでで止める。
        ApplyHiddenGroupState();
    }

    void OnDestroy()
    {
        if (m_CloseButton != null)
            m_CloseButton.onClick.RemoveListener(Close);

        if (m_BackdropButton != null)
            m_BackdropButton.onClick.RemoveListener(Close);
    }

    void OnDisable()
    {
        // タイトルを抜ける（StartSceneParent ごと非アクティブ化される）ときに開いたままだと、
        // 次にタイトルへ戻ったとき記事が開いた状態で復帰する。
        if (!IsVisible) return;

        IsVisible = false;
        m_SelectionBeforeOpen = null;
        ApplyHiddenGroupState();   // 既に非アクティブなので SetActive は呼ばない

        // 隠したままタイトルを抜けると、次に戻ったときロゴが消えたままになる。
        // ここは演出を挟めないので即座に戻す
        if (m_TitleLogoGroup != null)
        {
            m_TitleLogoGroup.DOKill();
            m_TitleLogoGroup.alpha = 1f;
        }

        OnClosed?.Invoke();
    }

    /// <summary>
    /// 記事を開く。開いた時点で既読にする。
    /// </summary>
    public void Open(GameNewsEntry entry, LocalizationLanguage language, FontSettingsSO fontSettings)
    {
        if (entry == null) return;

        // Awake より先にテキストを差し込まないよう、表示を先に済ませる
        gameObject.SetActive(true);

        TMP_FontAsset font = fontSettings != null ? fontSettings.GetFont(language) : null;

        SetText(m_TitleText, entry.GetTitle(language), font);
        SetText(m_DateText, entry.Date, font);
        SetText(m_BodyText, entry.GetBody(language), font);
        SetText(m_CloseButtonText, GameNewsUiText.Close(language), font);

        GameNewsReadState.MarkRead(entry.Id);

        EventSystem eventSystem = EventSystem.current;
        m_SelectionBeforeOpen = eventSystem != null ? eventSystem.currentSelectedGameObject : null;

        IsVisible = true;

        if (m_Group != null)
        {
            // 閉じかけのフェードが残っていると、開いた直後に透明へ引き戻される
            m_Group.DOKill();
            m_Group.interactable = true;
            m_Group.blocksRaycasts = true;
        }

        // スクロールを先頭へ戻す。レイアウトが確定する前に触ると位置が決まらないため、
        // 本文の高さを確定させてから設定する。
        ResetScrollToTop();

        // 開いた直後はキーボード・ゲームパッドの操作先を「閉じる」に置く
        if (eventSystem != null && m_CloseButton != null)
            eventSystem.SetSelectedGameObject(m_CloseButton.gameObject);

        FadeAsync(1f, this.GetCancellationTokenOnDestroy()).Forget();
        FadeTitleLogoAsync(0f, this.GetCancellationTokenOnDestroy()).Forget();
    }

    /// <summary>閉じる。開いていなければ何もしない。</summary>
    public void Close()
    {
        if (!IsVisible) return;

        IsVisible = false;

        if (m_Group != null)
        {
            m_Group.interactable = false;
            m_Group.blocksRaycasts = false;
        }

        EventSystem eventSystem = EventSystem.current;
        if (eventSystem != null)
        {
            // 破棄済み・非表示になっていることがあるので、生きているときだけ戻す
            GameObject restore = m_SelectionBeforeOpen != null && m_SelectionBeforeOpen.activeInHierarchy
                ? m_SelectionBeforeOpen
                : null;
            eventSystem.SetSelectedGameObject(restore);
        }

        m_SelectionBeforeOpen = null;

        CloseAsync(this.GetCancellationTokenOnDestroy()).Forget();
        FadeTitleLogoAsync(1f, this.GetCancellationTokenOnDestroy()).Forget();
        OnClosed?.Invoke();
    }

    /// <summary>
    /// タイトルロゴを開閉に合わせて隠す・戻す。
    ///
    /// ⚠️ ロゴは別キャンバス（TitleCanvas）にあり、専用のオーバーレイカメラが
    ///    UI Camera の後ろに積まれている。sortingOrder では前に出られないので、
    ///    このモーダルを読ませるにはロゴ側を消すしかない。
    /// </summary>
    async UniTaskVoid FadeTitleLogoAsync(float target, CancellationToken token)
    {
        if (m_TitleLogoGroup == null) return;

        try
        {
            // 設定画面のロゴ演出とぶつからないよう、必ず先に止める
            m_TitleLogoGroup.DOKill();
            await m_TitleLogoGroup.DOFade(target, m_FadeDuration)
                .SetUpdate(true)
                .SetLink(m_TitleLogoGroup.gameObject)
                .ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: token);
        }
        catch (OperationCanceledException)
        {
            // シーン破棄・タイトル終了。何もしない
        }
    }

    async UniTaskVoid CloseAsync(CancellationToken token)
    {
        await FadeAsync(0f, token);

        // フェード中に開き直されていたら、その表示を消してしまわない
        if (this == null || IsVisible) return;

        ApplyHiddenState();
    }

    async UniTask FadeAsync(float target, CancellationToken token)
    {
        if (m_Group == null) return;

        try
        {
            m_Group.DOKill();

            // ⚠️ SetUpdate(true) を外さないこと。タイトルは timeScale を落とす経路があり、
            //    スケール時間で回すとフェードが永久に終わらない（TitleNoticePanel と同じ理由）。
            await m_Group.DOFade(target, m_FadeDuration)
                .SetUpdate(true)
                .SetLink(gameObject)
                .ToUniTask(tweenCancelBehaviour: TweenCancelBehaviour.Kill, cancellationToken: token);
        }
        catch (OperationCanceledException)
        {
            // シーン破棄・タイトル終了。何もしない
        }
    }

    /// <summary>
    /// ゲームパッド・方向キーで本文をスクロールする。
    ///
    /// ⚠️ ここだけ Update を使っているのは、このモーダルの選択対象が「閉じる」1つしか無く、
    ///    UIcanvasCtrl の上下ナビゲーションでは本文が動かせないため。長い更新履歴が
    ///    パッドで最後まで読めなくなるのを避ける。開いているあいだしか走らせない。
    /// </summary>
    void Update()
    {
        if (!IsVisible || m_ScrollRect == null) return;

        float input = ReadScrollInput();
        if (Mathf.Approximately(input, 0f)) return;

        RectTransform content = m_ScrollRect.content;
        RectTransform viewport = m_ScrollRect.viewport != null
            ? m_ScrollRect.viewport
            : m_ScrollRect.transform as RectTransform;
        if (content == null || viewport == null) return;

        // スクロールできる高さが無い（本文が短い）ときは何もしない
        float scrollable = content.rect.height - viewport.rect.height;
        if (scrollable <= 1f) return;

        // ⚠️ 非スケール時間で動かすこと。タイトルは timeScale を落とす経路がある。
        float delta = input * m_PadScrollSpeed * Time.unscaledDeltaTime * viewport.rect.height / scrollable;
        m_ScrollRect.verticalNormalizedPosition =
            Mathf.Clamp01(m_ScrollRect.verticalNormalizedPosition + delta);
    }

    /// <summary>上方向が正。押されていなければ 0。</summary>
    static float ReadScrollInput()
    {
        float value = 0f;

        Gamepad pad = Gamepad.current;
        if (pad != null)
        {
            value += pad.rightStick.ReadValue().y;
            value += pad.leftStick.ReadValue().y;
            if (pad.dpad.up.isPressed) value += 1f;
            if (pad.dpad.down.isPressed) value -= 1f;
        }

        Keyboard keyboard = Keyboard.current;
        if (keyboard != null)
        {
            if (keyboard.upArrowKey.isPressed || keyboard.wKey.isPressed) value += 1f;
            if (keyboard.downArrowKey.isPressed || keyboard.sKey.isPressed) value -= 1f;
        }

        // スティックの遊びで勝手に動かないようにする
        return Mathf.Abs(value) < 0.2f ? 0f : Mathf.Clamp(value, -1f, 1f);
    }

    void ResetScrollToTop()
    {
        if (m_ScrollRect == null || m_ScrollRect.content == null) return;

        LayoutRebuilder.ForceRebuildLayoutImmediate(m_ScrollRect.content);
        m_ScrollRect.verticalNormalizedPosition = 1f;
    }

    void ApplyHiddenState()
    {
        ApplyHiddenGroupState();
        gameObject.SetActive(false);
    }

    void ApplyHiddenGroupState()
    {
        if (m_Group == null) return;

        m_Group.alpha = 0f;
        m_Group.interactable = false;
        m_Group.blocksRaycasts = false;
    }

    static void SetText(TMP_Text target, string value, TMP_FontAsset font)
    {
        if (target == null) return;

        target.text = value ?? string.Empty;
        if (font != null) target.font = font;
    }
}
