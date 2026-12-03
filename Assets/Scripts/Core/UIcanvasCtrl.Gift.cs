using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public partial class UIcanvasCtrl : MonoBehaviour
{
    /// <summary>HUD の配布アイコンの前後関係。UI Canvas(0) より手前、各ダイアログより奥。</summary>
    const int GIFT_HUD_SORTING_ORDER = 40;

    /// <summary>配布アイコンの表示条件を見直す間隔（秒）。</summary>
    const float GIFT_HUD_REFRESH_INTERVAL = 1f;

    [Header("配布イベント")]
    [Tooltip("配布する内容のカタログ。未設定なら配布アイコンは出ない")]
    [SerializeField] GiftCatalogSO m_GiftCatalog;

    [Tooltip("HUD の配布アイコンに使う画像。未設定なら文字だけのボタンになる")]
    [SerializeField] Sprite m_GiftHudIconSprite;

    [Tooltip("HUD の配布アイコンの位置（画面右上からの相対・px）")]
    [SerializeField] Vector2 m_GiftHudIconAnchoredPosition = new Vector2(-40f, -180f);

    [Tooltip("HUD の配布アイコンの大きさ（px）")]
    [SerializeField] Vector2 m_GiftHudIconSize = new Vector2(84f, 84f);

    [Tooltip("配布アイコンのラベル（画像未設定時に出る文言・「配布」）")]
    [SerializeField] TextDataSO m_GiftHudLabelText;

    [Tooltip("配布一覧の見出し（「配布物」）")]
    [SerializeField] TextDataSO m_GiftTitleText;

    [Tooltip("受け取れるものが無いときの文言（「受け取れる配布物はありません」）")]
    [SerializeField] TextDataSO m_GiftEmptyText;

    [Tooltip("受け取りボタン（「受け取る」）")]
    [SerializeField] TextDataSO m_GiftClaimText;

    [Tooltip("閉じるボタン（「閉じる」）")]
    [SerializeField] TextDataSO m_GiftCloseText;

    [Tooltip("個数の書式。{0} に個数が入る（「×{0}」）")]
    [SerializeField] TextDataSO m_GiftCountFormatText;

    [Tooltip("空きが足りないときの文言（「インベントリに空きがありません」）")]
    [SerializeField] TextDataSO m_GiftInventoryFullText;

    [Tooltip("受け取れたときの文言（「受け取りました」）")]
    [SerializeField] TextDataSO m_GiftClaimedText;

    [SerializeField, Tooltip("OasGameHud prefabに保存した配布HUD root")]
    GameObject m_GiftHudRoot;
    [SerializeField] Button m_GiftHudButton;
    [SerializeField] TMP_Text m_GiftHudLabel;
    [SerializeField] TMP_Text m_GiftHudBadgeText;
    bool m_GiftHudReferenceWarned;
    bool m_IsGiftPanelOpen;

    /// <summary>
    /// 配布アイコンの表示・件数を定期的に見直す。
    ///
    /// ⚠️ Update ではなく UniTask の待機ループで回す（プロジェクト規約）。
    ///    表示条件は「セーブのロード完了・惑星への着地・受け取り済み件数」など
    ///    通知元がばらばらなので、変化点を全部拾うより 1 秒ごとに見直すほうが漏れない。
    ///    やっているのは未受け取り件数の数え上げだけで、カタログは数件しかない。
    /// </summary>
    async UniTaskVoid RunGiftHudLoopAsync()
    {
        try
        {
            while (true)
            {
                RefreshGiftHudIcon();
                await UniTask.Delay(TimeSpan.FromSeconds(GIFT_HUD_REFRESH_INTERVAL),
                    cancellationToken: this.GetCancellationTokenOnDestroy());
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>配布アイコンの表示状態と件数を作り直す。</summary>
    public void RefreshGiftHudIcon()
    {
        int unclaimed = CountUnclaimedGifts();
        bool visible = unclaimed > 0 && IsGiftHudAllowed();

        if (!visible)
        {
            if (m_GiftHudRoot != null) m_GiftHudRoot.SetActive(false);
            return;
        }

        EnsureGiftHudIcon();
        if (m_GiftHudRoot == null) return;

        m_GiftHudRoot.SetActive(true);
        if (m_GiftHudLabel != null)
            m_GiftHudLabel.text = m_GiftHudIconSprite != null
                ? string.Empty
                : GetLocalizedCasinoText(m_GiftHudLabelText, "配布");
        if (m_GiftHudBadgeText != null) m_GiftHudBadgeText.text = unclaimed.ToString();
    }

    int CountUnclaimedGifts()
    {
        if (m_GiftCatalog == null) return 0;
        if (SaveManager.Instance == null || !SaveManager.Instance.IsLoadCompleted) return 0;

        List<GiftCatalogSO.GiftEntry> entries = GiftService.CollectUnclaimed(m_GiftCatalog);
        return entries.Count;
    }

    /// <summary>
    /// 配布アイコンを出してよい状況か。
    /// タイトル周回中・惑星間移動中・カジノ惑星滞在中・カジノのプレイ中・家のミニゲーム中は出さない。
    ///
    /// ⚠️ 家のミニゲーム中を見るのは、筐体のディスプレイに映す方式では暗幕も sortingOrder も
    ///    このアイコンを覆わないため。常設HUDの一括退避（SetGlobalUiHiddenForHouseMiniGame）は
    ///    CanvasGroup 単位で、このアイコンは自前の入れ子 Canvas なので対象に入らない。
    ///    開閉の瞬間は HouseMiniGameHost が RefreshGiftHudIcon を呼んで即座に反映する
    ///    （1 秒の見直しループを待つと、開いた直後の 1 秒だけ画面の右端に残る）。
    /// </summary>
    bool IsGiftHudAllowed()
    {
        if (m_IsGiftPanelOpen) return false;
        if (SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying) return false;
        if (SaveManager.Instance == null || !SaveManager.Instance.IsPlaySessionActive) return false;
        if (SaveManager.Instance.MaxReachedGrowthStage < 1) return false;
        if (m_IsAtCasinoPlanet || m_IsMovingToPlanet) return false;
        if (IsCasinoPlaying) return false;
        if (onOverviewMode) return false;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest) return false;
        if (IsSideHudPanelOpen || IsBuildInventoryHudVisible || !CanShowMockBTopHud()) return false;

        return true;
    }

    void EnsureGiftHudIcon()
    {
        if (m_GiftHudRoot != null)
        {
            if (Application.isPlaying && m_GiftHudButton != null)
            {
                m_GiftHudButton.onClick.RemoveListener(OpenGiftPanel_Event);
                m_GiftHudButton.onClick.AddListener(OpenGiftPanel_Event);
            }
            return;
        }

        if (Application.isPlaying)
        {
            if (!m_GiftHudReferenceWarned)
            {
                m_GiftHudReferenceWarned = true;
                Debug.LogError("[OAS HUD] 保存済み配布HUDが未割当です。OasGameHudAuthoringを実行してください。", this);
            }
            return;
        }

#if UNITY_EDITOR
        BuildGiftHudIconForEditor();
#endif
    }

#if UNITY_EDITOR
    public void EditorBuildSavedGiftHud()
    {
        if (Application.isPlaying)
            throw new InvalidOperationException("Play中は配布HUDを構築できません。");
        if (m_GiftHudRoot == null) BuildGiftHudIconForEditor();
        if (m_GiftHudButton == null) return;
        RectTransform rect = m_GiftHudButton.transform as RectTransform;
        rect.anchorMin = rect.anchorMax = Vector2.one;
        rect.pivot = Vector2.one;
        rect.anchoredPosition = new Vector2(-198f, -36f);
        rect.sizeDelta = new Vector2(46f, 46f);
        rect.localScale = Vector3.one;
        OasRoundedGraphic surface = OasHudTheme.AddSurface(m_GiftHudButton.gameObject, OasHudTheme.Card, 5f, 1f);
        m_GiftHudButton.targetGraphic = surface;
        TMP_Text[] labels = m_GiftHudButton.GetComponentsInChildren<TMP_Text>(true);
        for (int i = 0; i < labels.Length; i++)
        {
            TMP_Text label = labels[i];
            if (label == null || label == m_GiftHudBadgeText) continue;
            m_GiftHudLabel = label;
            label.gameObject.SetActive(true);
            label.text = m_GiftHudIconSprite != null
                ? string.Empty
                : GetLocalizedCasinoText(m_GiftHudLabelText, "配布");
            label.fontSize = 10f;
            label.enableAutoSizing = true;
            label.fontSizeMin = 6f;
            label.fontSizeMax = 10f;
            label.alignment = TextAlignmentOptions.Center;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.rectTransform.anchorMin = Vector2.zero;
            label.rectTransform.anchorMax = Vector2.one;
            label.rectTransform.offsetMin = new Vector2(4f, 4f);
            label.rectTransform.offsetMax = new Vector2(-4f, -4f);
            break;
        }
        Transform icon = m_GiftHudButton.transform.Find("Icon");
        if (icon is RectTransform iconRect)
        {
            iconRect.anchorMin = Vector2.zero;
            iconRect.anchorMax = Vector2.one;
            iconRect.offsetMin = new Vector2(10f, 10f);
            iconRect.offsetMax = new Vector2(-10f, -10f);
        }
        Transform badge = m_GiftHudButton.transform.Find("Badge");
        if (badge is RectTransform badgeRect)
        {
            badgeRect.anchoredPosition = new Vector2(-1f, -1f);
            badgeRect.sizeDelta = new Vector2(16f, 16f);
        }
        if (m_GiftHudBadgeText != null) m_GiftHudBadgeText.fontSize = 9f;
        foreach (Graphic graphic in m_GiftHudButton.GetComponentsInChildren<Graphic>(true))
        {
            if (graphic == null || graphic == surface || graphic == m_GiftHudLabel ||
                graphic == m_GiftHudBadgeText || graphic.transform == icon || graphic.transform == badge)
                continue;
            graphic.enabled = false;
        }
        m_GiftHudButton.onClick.RemoveAllListeners();
    }

    void BuildGiftHudIconForEditor()
    {

        int uiLayer = LayerMask.NameToLayer("UI");
        if (uiLayer < 0) uiLayer = gameObject.layer;

        var root = new GameObject("GiftHudIcon", typeof(RectTransform));
        root.transform.SetParent(transform, false);
        RetroUiFactory.CreateNestedCanvas(root, GIFT_HUD_SORTING_ORDER, uiLayer);
        RetroUiFactory.Stretch((RectTransform)root.transform);

        TMP_FontAsset font = m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null;

        m_GiftHudButton = RetroUiFactory.CreateButton(
            root.transform, "Button",
            m_GiftHudIconSprite != null ? string.Empty : GetLocalizedCasinoText(m_GiftHudLabelText, "配布"),
            22f, font, OpenGiftPanel_Event);

        RectTransform buttonRect = (RectTransform)m_GiftHudButton.transform;
        buttonRect.anchorMin = new Vector2(1f, 1f);
        buttonRect.anchorMax = new Vector2(1f, 1f);
        buttonRect.pivot = new Vector2(1f, 1f);
        buttonRect.anchoredPosition = m_GiftHudIconAnchoredPosition;
        buttonRect.sizeDelta = m_GiftHudIconSize;

        if (m_GiftHudIconSprite != null)
        {
            Image icon = RetroUiFactory.CreateImage(m_GiftHudButton.transform, "Icon", Color.white);
            icon.sprite = m_GiftHudIconSprite;
            icon.preserveAspect = true;
            RectTransform iconRect = icon.rectTransform;
            RetroUiFactory.Stretch(iconRect);
            iconRect.offsetMin = new Vector2(12f, 12f);
            iconRect.offsetMax = new Vector2(-12f, -12f);
        }

        // 未受け取り件数のバッジ
        Image badge = RetroUiFactory.CreateImage(
            m_GiftHudButton.transform, "Badge", new Color(0.78f, 0.20f, 0.16f, 0.95f));
        RectTransform badgeRect = badge.rectTransform;
        badgeRect.anchorMin = new Vector2(1f, 1f);
        badgeRect.anchorMax = new Vector2(1f, 1f);
        badgeRect.pivot = new Vector2(0.5f, 0.5f);
        badgeRect.anchoredPosition = new Vector2(2f, 2f);
        badgeRect.sizeDelta = new Vector2(34f, 34f);

        m_GiftHudBadgeText = RetroUiFactory.CreateText(
            badge.transform, "Count", "0", 20f, TextAlignmentOptions.Center, font);
        m_GiftHudBadgeText.color = Color.white;
        RetroUiFactory.Stretch(m_GiftHudBadgeText.rectTransform);

        RetroUiFactory.ApplyLayerRecursively(root.transform, uiLayer);
        m_GiftHudRoot = root;
    }
#endif

    /// <summary>配布一覧を開く（ボタンの onClick から呼ぶ）。</summary>
    public void OpenGiftPanel_Event()
    {
        OpenGiftPanelAsync().Forget();
    }

    async UniTaskVoid OpenGiftPanelAsync()
    {
        if (m_IsGiftPanelOpen) return;
        if (m_GiftCatalog == null || BOInventory == null) return;

        m_IsGiftPanelOpen = true;

        // 開いているあいだはアイコンを畳む（暗幕の裏に残さない）
        if (m_GiftHudRoot != null) m_GiftHudRoot.SetActive(false);

        CursorLockMode previousLockState = Cursor.lockState;
        bool previousCursorVisible = Cursor.visible;
        // ⚠️ カーソルの表示はゲームパッドかどうかで分けること（House 側と同じ理由）。
        m_Home_CameraMoveCtrl?.DisableCameraControlForGameplayUi(!IsGamepadActive);

        try
        {
            var texts = new GiftPanelCtrl.Texts
            {
                Title = GetLocalizedCasinoText(m_GiftTitleText, "配布物"),
                Empty = GetLocalizedCasinoText(m_GiftEmptyText, "受け取れる配布物はありません"),
                Claim = GetLocalizedCasinoText(m_GiftClaimText, "受け取る"),
                Close = GetLocalizedCasinoText(m_GiftCloseText, "閉じる"),
                CountFormat = GetLocalizedCasinoText(m_GiftCountFormatText, "×{0}"),
                InventoryFull = GetLocalizedCasinoText(m_GiftInventoryFullText, "インベントリに空きがありません"),
                Claimed = GetLocalizedCasinoText(m_GiftClaimedText, "受け取りました"),
            };

            await GiftPanelCtrl.ShowAsync(
                m_GiftCatalog,
                BOInventory,
                texts,
                m_FontSettings != null ? m_FontSettings.GetFont(m_CurrentLanguage) : null,
                GetLocalizedCasinoText,
                OnGiftClaimed,
                ResolveGameplayCanvas(),
                this.GetCancellationTokenOnDestroy());
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            Debug.LogError($"[UIcanvasCtrl.Gift] 配布一覧でエラー: {e}");
        }
        finally
        {
            m_IsGiftPanelOpen = false;

            // ⚠️ カメラ操作の復帰は必ず通すこと。抜けるとカメラが二度と動かせなくなる。
            Cursor.lockState = previousLockState;
            Cursor.visible = previousCursorVisible;
            m_Home_CameraMoveCtrl?.EnableCameraControlForGameplay();

            RefreshGiftHudIcon();
        }
    }

    /// <summary>1件受け取ったときの反映。インベントリ表示とアイコンを作り直す。</summary>
    void OnGiftClaimed()
    {
        RefreshInventory();

        // ⚠️ OnInventoryChanged を必ず発火すること。RefreshInventory が作り直すのは建築ダイアログの
        //    アイコン枠だけで、アイテムスライダー（ItemSliderCtrl）はこのイベントでしか作り直されない。
        //    忘れると「受け取ったのにスライダーに出てこない」状態になる。
        //    ショップ購入・デバッグ追加・回収も同じ並び（RefreshInventory → OnInventoryChanged）である。
        OnInventoryChanged?.Invoke();

        // 配布は一度きりなので、受け取った直後に書き出す（ショップ購入と同じ扱い）。
        // ⚠️ MarkDirty だけだと、オートセーブ前に落ちたときに受け取り自体が無かったことになる。
        // ⚠️ ゲスト判定は呼び出し側でも弾くこと。ショップ購入・回収も同じく分岐している。
        //    現状この分岐は到達しない（GiftService.TryClaim がゲストを先に弾くので、
        //    ここへ来る時点で IsGuest は必ず false）。承知のうえで多重防御として残す —
        //    TryClaim 側の判定順が変わっても、ゲストのセーブを書き出さない層が1つ残る。
        SaveManager.Instance?.MarkDirty();
        if (!SpaceCasino.Network.MultiplayerSession.IsGuest)
            SaveManager.Instance?.SaveImmediateAsync().Forget();
    }
}
