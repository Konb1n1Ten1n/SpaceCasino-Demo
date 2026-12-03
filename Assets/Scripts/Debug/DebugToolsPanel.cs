#if SPACECASINO_DEBUG
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using SpaceCasino.Story;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

/// <summary>
/// インゲームデバッグパネル。F12 で開閉する。
/// プレハブを持たず全UIをコード生成するため、SPACECASINO_DEBUG が未定義なら痕跡が一切残らない。
/// </summary>
public class DebugToolsPanel : MonoBehaviour
{
    static DebugToolsPanel s_Instance;

    Canvas        m_Canvas;
    GameObject    m_PanelRoot;   // 開閉対象
    RectTransform m_Content;     // ScrollView の Content

    TMP_FontAsset m_Font;        // シーン内の既存TMPテキストから解決したフォント

    // 実行時に再構築する動的セクションの参照
    RectTransform      m_SlotReelContainer;
    Toggle             m_SlotEnableToggle;
    TMP_InputField     m_SlotAllSameInput;
    TMP_Dropdown       m_InventoryDropdown;
    readonly List<BuildObjectData> m_InventoryOptions = new List<BuildObjectData>();
    TMP_InputField     m_StarChipInput;
    TMP_Dropdown m_GrowthStageDropdown;
    TextMeshProUGUI m_GrowthStatus;
    Button m_GrowthApplyButton;
    Button m_GrowthClearButton;
    HomePlanetTerrainApplier m_GrowthTerrain;
    float m_NextGrowthStatusTime;
    Button m_EndingPreviewButton;

    // 建築オブジェクトセクション
    TextMeshProUGUI m_BuildObjectProbeText;
    TextMeshProUGUI m_MeshLodStartValueText;
    TextMeshProUGUI m_MeshLodStepValueText;
    TextMeshProUGUI m_CullDistanceValueText;
    Slider m_MeshLodStartSlider;
    Slider m_MeshLodStepSlider;
    Slider m_CullDistanceSlider;
    SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer m_BrgRenderer;
    PlanetCtrl m_ProbePlanetCtrl;
    bool m_SlidersSynced;
    float m_ProbeTimer;
    readonly System.Text.StringBuilder m_ProbeBuilder = new System.Text.StringBuilder(256);

    // 判定ボックス可視化
    Slider m_JudgeBoxDistanceSlider;
    TextMeshProUGUI m_JudgeBoxDistanceValueText;
    TextMeshProUGUI m_JudgeBoxStatsText;
    float m_JudgeBoxOverlayTimer;
    float m_PendingCullDistance = -1f;

    static readonly List<string> s_SuitOptions = new List<string> { "スペード", "ハート", "ダイヤ", "クラブ", "ジョーカー" };
    static readonly List<string> s_RankOptions = new List<string>
    {
        "ジョーカー", "A", "2", "3", "4", "5", "6", "7", "8", "9", "10", "J", "Q", "K",
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (s_Instance != null) return;
        var go = new GameObject("[DebugToolsPanel]");
        DontDestroyOnLoad(go);
        s_Instance = go.AddComponent<DebugToolsPanel>();
    }

    void Awake()
    {
        ResolveFont();
        BuildCanvas();     // Canvas / CanvasScaler / GraphicRaycaster / ScrollView / 背景を生成
        BuildSections();   // セクション1〜8のUIを生成
        m_PanelRoot.SetActive(false);
    }

    // デバッグ専用コードのため例外的に Update を使用する（リリースビルドには含まれない）
    void Update()
    {
        if (Keyboard.current != null && Keyboard.current.f12Key.wasPressedThisFrame)
        {
            bool show = !m_PanelRoot.activeSelf;
            m_PanelRoot.SetActive(show);
            if (show) RefreshDynamicSections();
        }

        // 判定ボックスの可視化はパネルの開閉に関係なく追従させる（畳んで世界を見るため）
        if (BuildObjectJudgeBoxOverlay.Enabled)
            TickJudgeBoxOverlay();

        // 画面中央の建築オブジェクトは毎フレーム変わるので、パネルを開いている間だけ追従させる
        if (m_PanelRoot != null && m_PanelRoot.activeSelf)
        {
            RefreshBuildObjectProbe();
            // 演出完了・移動完了・ロードなど、デバッグUI外からの状態変更も表示へ反映する。
            if (Time.unscaledTime >= m_NextGrowthStatusTime)
            {
                m_NextGrowthStatusTime = Time.unscaledTime + 0.25f;
                RefreshGrowthSection();
                RefreshEndingPreviewButton();
            }
        }
    }

    // ====================================================================
    //  Canvas / 骨格構築
    // ====================================================================

    void ResolveFont()
    {
        if (m_Font != null) return;
        var anyText = FindAnyObjectByType<TextMeshProUGUI>();
        if (anyText != null && anyText.font != null)
            m_Font = anyText.font;
    }

    void BuildCanvas()
    {
        // EventSystem（既存があれば流用、なければ Input System 用を生成）
        if (FindAnyObjectByType<EventSystem>() == null)
        {
            var esGo = new GameObject("[DebugEventSystem]", typeof(EventSystem), typeof(InputSystemUIInputModule));
            DontDestroyOnLoad(esGo);
        }

        m_Canvas = gameObject.AddComponent<Canvas>();
        m_Canvas.renderMode  = RenderMode.ScreenSpaceOverlay;
        // TMP_Dropdown.Show() が生成するリストCanvas(sortingOrder=30000固定)より
        // 必ず背面になるよう 30000 未満にする。ゲームUIより手前は維持される。
        m_Canvas.sortingOrder = 29000;

        var scaler = gameObject.AddComponent<CanvasScaler>();
        scaler.uiScaleMode         = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight  = 0.5f;

        gameObject.AddComponent<GraphicRaycaster>();

        // パネル本体（画面右側・幅640px・半透明黒背景）
        m_PanelRoot = new GameObject("PanelRoot", typeof(RectTransform), typeof(Image));
        m_PanelRoot.transform.SetParent(transform, false);
        var panelRt = (RectTransform)m_PanelRoot.transform;
        panelRt.anchorMin        = new Vector2(1f, 0f);
        panelRt.anchorMax        = new Vector2(1f, 1f);
        panelRt.pivot            = new Vector2(1f, 1f);
        panelRt.sizeDelta        = new Vector2(640f, 0f);
        panelRt.anchoredPosition = Vector2.zero;
        m_PanelRoot.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.86f);

        // 赤字ヘッダー
        var header = CreateTMPText("Header", panelRt, TextAlignmentOptions.Center);
        header.text      = "DEBUG TOOLS（リリースビルド禁止）";
        header.color     = Color.red;
        header.fontStyle = FontStyles.Bold;
        header.fontSize  = 22f;
        var headerRt = header.rectTransform;
        headerRt.anchorMin        = new Vector2(0f, 1f);
        headerRt.anchorMax        = new Vector2(1f, 1f);
        headerRt.pivot            = new Vector2(0.5f, 1f);
        headerRt.sizeDelta        = new Vector2(0f, 44f);
        headerRt.anchoredPosition = Vector2.zero;

        // スクロールビュー
        var scrollGo = new GameObject("Scroll", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        scrollGo.transform.SetParent(panelRt, false);
        var scrollRt = (RectTransform)scrollGo.transform;
        scrollRt.anchorMin = new Vector2(0f, 0f);
        scrollRt.anchorMax = new Vector2(1f, 1f);
        scrollRt.offsetMin = new Vector2(0f, 0f);
        scrollRt.offsetMax = new Vector2(0f, -44f);
        scrollGo.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.001f); // スクロール操作用の透明レイキャストターゲット
        var scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical   = true;
        scrollRect.scrollSensitivity = 28f;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;

        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
        viewport.transform.SetParent(scrollRt, false);
        var vpRt = (RectTransform)viewport.transform;
        vpRt.anchorMin = Vector2.zero;
        vpRt.anchorMax = Vector2.one;
        vpRt.offsetMin = Vector2.zero;
        vpRt.offsetMax = Vector2.zero;
        vpRt.pivot     = new Vector2(0f, 1f);
        viewport.GetComponent<Image>().color = Color.white;
        viewport.GetComponent<Mask>().showMaskGraphic = false;

        var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        contentGo.transform.SetParent(vpRt, false);
        m_Content = (RectTransform)contentGo.transform;
        m_Content.anchorMin        = new Vector2(0f, 1f);
        m_Content.anchorMax        = new Vector2(1f, 1f);
        m_Content.pivot            = new Vector2(0.5f, 1f);
        m_Content.anchoredPosition = Vector2.zero;
        m_Content.sizeDelta        = Vector2.zero;
        var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
        vlg.padding = new RectOffset(12, 12, 12, 12);
        vlg.spacing = 6f;
        vlg.childControlWidth      = true;
        vlg.childControlHeight     = true;
        vlg.childForceExpandWidth  = true;
        vlg.childForceExpandHeight = false;
        var fitter = contentGo.GetComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scrollRect.viewport = vpRt;
        scrollRect.content  = m_Content;
    }

    void BuildSections()
    {
        BuildEndingPreviewSection();
        BuildChinchiroSection();
        BuildSlotSection();
        BuildRouletteSection();
        BuildPlayCardSection();
        BuildInventorySection();
        BuildStarChipSection();
        BuildGrowthSection();
        BuildShopSection();
        BuildNpcSection();
        BuildSkyMeteorSection();
        BuildBuildObjectSection();
    }

    void RefreshDynamicSections()
    {
        RefreshEndingPreviewButton();
        RefreshGrowthSection();
        RefreshSlotSection();
        RefreshInventorySection();
        if (m_Content != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(m_Content);
    }

    void BuildEndingPreviewSection()
    {
        m_EndingPreviewButton = AddButton("エンディングをプレビュー", m_Content, PlayEndingPreview);
        AddLabel("ニュース6本を再生します。物語の進行は保存しません。");
        AddLabel("監視塔や門を見るには、カジノ惑星で対象に視点を向けてください。");
    }

    void RefreshEndingPreviewButton() =>
        m_EndingPreviewButton.interactable = StoryDirector.CanPlayEndingPreview;

    void PlayEndingPreview()
    {
        if (StoryDirector.TryPlayEndingPreview())
            m_PanelRoot.SetActive(false);
        else
            RefreshEndingPreviewButton();
    }

    // ====================================================================
    //  セクション: チンチロ
    // ====================================================================

    void BuildChinchiroSection()
    {
        AddSectionHeader("チンチロ");
        AddLabel("出目（サイコロ 1 / 2 / 3）");

        var diceOptions = new List<string> { "1", "2", "3", "4", "5", "6" };
        var row = AddRow();
        for (int d = 0; d < 3; d++)
        {
            int di = d;
            int cur = Mathf.Clamp(CasinoDebugState.ChinchiroDice[di] - 1, 0, 5);
            CreateDropdown(row, diceOptions, cur, i => CasinoDebugState.ChinchiroDice[di] = i + 1);
        }

        AddLabel("適用モード");
        var modeOptions = new List<string> { "OFF", "次の1回", "常時" };
        CreateDropdown(m_Content, modeOptions, (int)CasinoDebugState.ChinchiroMode,
            i => CasinoDebugState.ChinchiroMode = (CasinoDebugState.ForceMode)i);
    }

    // ====================================================================
    //  セクション: スロット
    // ====================================================================

    void BuildSlotSection()
    {
        AddSectionHeader("スロット");
        m_SlotEnableToggle = AddToggle("強制停止を有効化", CasinoDebugState.SlotForceEnabled, m_Content,
            v => CasinoDebugState.SlotForceEnabled = v);

        var containerGo = new GameObject("SlotReelContainer", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
        containerGo.transform.SetParent(m_Content, false);
        var vlg = containerGo.GetComponent<VerticalLayoutGroup>();
        vlg.spacing = 4f;
        vlg.childControlWidth      = true;
        vlg.childControlHeight     = true;
        vlg.childForceExpandWidth  = true;
        vlg.childForceExpandHeight = false;
        containerGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        m_SlotReelContainer = (RectTransform)containerGo.transform;

        AddLabel("全リール同一アイコンで当たりを再現");
        var row = AddRow();
        m_SlotAllSameInput = AddInputField("0", row);
        AddButton("全リール同一で当たり", row, OnSlotAllSameClicked);
    }

    void RefreshSlotSection()
    {
        if (m_SlotReelContainer == null) return;

        for (int i = m_SlotReelContainer.childCount - 1; i >= 0; i--)
            Destroy(m_SlotReelContainer.GetChild(i).gameObject);

        if (m_SlotEnableToggle != null)
            m_SlotEnableToggle.SetIsOnWithoutNotify(CasinoDebugState.SlotForceEnabled);

        var slot = FindAnyObjectByType<SlotCtrl>();
        if (slot == null)
        {
            var note = CreateTMPText("Note", m_SlotReelContainer, TextAlignmentOptions.MidlineLeft);
            note.text     = "（スロット未ロード）";
            note.color    = new Color(1f, 0.7f, 0.7f);
            note.fontSize = 15f;
            AddLayoutElement(note.gameObject, 22f);
            return;
        }

        int reelCount = slot.DebugReelCount;
        for (int r = 0; r < reelCount; r++)
        {
            int reelIndex = r;
            int iconCount = slot.DebugGetReelIconCount(reelIndex);

            var options = new List<string> { "ランダム" };
            for (int ic = 0; ic < iconCount; ic++)
                options.Add(ic.ToString());

            var row = AddRow(m_SlotReelContainer);
            var lbl = CreateTMPText("L", row, TextAlignmentOptions.MidlineLeft);
            lbl.text     = $"リール{reelIndex + 1}";
            lbl.fontSize = 16f;

            int forced = (reelIndex < CasinoDebugState.SlotForcedIcons.Length)
                ? CasinoDebugState.SlotForcedIcons[reelIndex] : -1;
            int cur = forced >= 0 ? Mathf.Clamp(forced + 1, 0, options.Count - 1) : 0;

            CreateDropdown(row, options, cur, idx =>
            {
                if (reelIndex < CasinoDebugState.SlotForcedIcons.Length)
                    CasinoDebugState.SlotForcedIcons[reelIndex] = idx == 0 ? -1 : idx - 1;
            });
        }
    }

    void OnSlotAllSameClicked()
    {
        if (!int.TryParse(m_SlotAllSameInput.text, out int icon))
            icon = 0;

        var slot = FindAnyObjectByType<SlotCtrl>();
        int reelCount = slot != null ? slot.DebugReelCount : CasinoDebugState.SlotForcedIcons.Length;
        for (int i = 0; i < CasinoDebugState.SlotForcedIcons.Length; i++)
            CasinoDebugState.SlotForcedIcons[i] = i < reelCount ? icon : -1;

        CasinoDebugState.SlotForceEnabled = true;
        RefreshSlotSection();
        if (m_Content != null)
            LayoutRebuilder.ForceRebuildLayoutImmediate(m_Content);
        Debug.Log($"[DebugTools] 全リールをアイコン{icon}に強制設定しました");
    }

    // ====================================================================
    //  セクション: ルーレット
    // ====================================================================

    void BuildRouletteSection()
    {
        AddSectionHeader("ルーレット");
        AddLabel("インさせるポケット番号（0〜36）");

        var options = new List<string>();
        for (int i = 0; i <= 36; i++)
            options.Add(i.ToString());
        CreateDropdown(m_Content, options, Mathf.Clamp(CasinoDebugState.RouletteForcedPocket, 0, 36),
            i => CasinoDebugState.RouletteForcedPocket = i);

        AddToggle("強制インを有効化", CasinoDebugState.RouletteForceEnabled, m_Content,
            v => CasinoDebugState.RouletteForceEnabled = v);

        AddLabel("着地後の配当表示（収録用）");
        var resultOptions = new List<string> { "通常（桁が回る）", "即確定（静止表示）", "非表示" };
        CreateDropdown(m_Content, resultOptions, (int)CasinoDebugState.RouletteResultMode,
            i => CasinoDebugState.RouletteResultMode = (CasinoDebugState.RouletteResultDisplay)i);
    }

    // ====================================================================
    //  セクション: プレイカード
    // ====================================================================

    void BuildPlayCardSection()
    {
        AddSectionHeader("プレイカード");

        // ポーカー（ローカルプレイヤー = スロット0）
        AddLabel("ポーカー（ローカルプレイヤー手札）");
        while (CasinoDebugDealSettings.PokerHands.Count < 1)
            CasinoDebugDealSettings.PokerHands.Add(new CasinoDebugPokerHandEntry());
        var poker = CasinoDebugDealSettings.PokerHands[0];
        AddToggle("ローカル手札を有効化", poker.enabled, m_Content, v => poker.enabled = v);
        AddCardEntryRow("カード1", poker.card1);
        AddCardEntryRow("カード2", poker.card2);

        // バカラ
        AddLabel("バカラ");
        AddCardEntryRow("Player 1", CasinoDebugDealSettings.BaccaratPlayer1);
        AddCardEntryRow("Banker 1", CasinoDebugDealSettings.BaccaratBanker1);
        AddCardEntryRow("Player 2", CasinoDebugDealSettings.BaccaratPlayer2);
        AddCardEntryRow("Banker 2", CasinoDebugDealSettings.BaccaratBanker2);

        // ブラックジャック
        AddLabel("ブラックジャック");
        AddCardEntryRow("初期 Player1", CasinoDebugDealSettings.BlackjackInitPlayer1);
        AddCardEntryRow("初期 Dealer1", CasinoDebugDealSettings.BlackjackInitDealer1);
        AddCardEntryRow("初期 Player2", CasinoDebugDealSettings.BlackjackInitPlayer2);
        AddCardEntryRow("初期 Dealer2", CasinoDebugDealSettings.BlackjackInitDealer2);
        AddCardEntryRow("次のヒット", CasinoDebugDealSettings.BlackjackNextHit);
    }

    void AddCardEntryRow(string label, CasinoDebugCardEntry entry)
    {
        var row = AddRow();
        AddToggle(label, entry.enabled, row, v => entry.enabled = v);
        CreateDropdown(row, s_SuitOptions, Mathf.Clamp((int)entry.suit, 0, s_SuitOptions.Count - 1),
            i => entry.suit = (CasinoDebugSuit)i);
        CreateDropdown(row, s_RankOptions, Mathf.Clamp((int)entry.rank, 0, s_RankOptions.Count - 1),
            i => entry.rank = (CasinoDebugRank)i);
    }

    // ====================================================================
    //  セクション: インベントリ
    // ====================================================================

    void BuildInventorySection()
    {
        AddSectionHeader("インベントリ");
        AddLabel("建築オブジェクトを追加");
        var row = AddRow();
        m_InventoryDropdown = CreateDropdown(row, new List<string> { "（未取得）" }, 0, null);
        AddButton("追加", row, OnInventoryAddClicked);
    }

    void RefreshInventorySection()
    {
        if (m_InventoryDropdown == null) return;

        m_InventoryOptions.Clear();
        var labels = new List<string>();

        ShopManager shop = ShopManager.Instance;
        if (shop != null && shop.DebugDataBase != null && shop.DebugDataBase.BuildObjList != null)
        {
            foreach (BuildObjectData bod in shop.DebugDataBase.BuildObjList)
            {
                if (bod == null) continue;
                m_InventoryOptions.Add(bod);
                labels.Add(bod.name);
            }
        }

        if (labels.Count == 0)
            labels.Add("（カタログ未ロード）");

        m_InventoryDropdown.ClearOptions();
        m_InventoryDropdown.AddOptions(labels);
        m_InventoryDropdown.value = 0;
        m_InventoryDropdown.RefreshShownValue();
    }

    void OnInventoryAddClicked()
    {
        if (m_InventoryOptions.Count == 0)
        {
            Debug.LogWarning("[DebugTools] 建築カタログが空です（CasinoScene/ShopManager 未ロードの可能性）");
            return;
        }

        int idx = Mathf.Clamp(m_InventoryDropdown.value, 0, m_InventoryOptions.Count - 1);
        var ui = FindAnyObjectByType<UIcanvasCtrl>();
        if (ui == null)
        {
            Debug.LogWarning("[DebugTools] UIcanvasCtrl が見つかりません");
            return;
        }
        ui.DebugAddBuildObject(m_InventoryOptions[idx]);
    }

    // ====================================================================
    //  セクション: StarChip
    // ====================================================================

    void BuildGrowthSection()
    {
        AddSectionHeader("緑化段階（今回のプレイだけ）");
        m_GrowthStatus = AddLabel("ホーム惑星の準備を待っています");
        AddLayoutElement(m_GrowthStatus.gameObject, 50f);
        var row = AddRow();
        m_GrowthStageDropdown = CreateDropdown(row,
            new List<string> { "段階 0", "段階 1", "段階 2", "段階 3", "段階 4" }, 0, null);
        m_GrowthApplyButton = AddButton("適用", row, ApplyDebugGrowth);
        m_GrowthClearButton = AddButton("通常へ戻す", row, ClearDebugGrowth);
        AddLabel("保存・到達報酬は変更せず、ホーム惑星でのみ指定できます");
    }

    void BindGrowthTerrain()
    {
        var planet = SaveManager.Instance != null ? SaveManager.Instance.GetPlanetCtrl() : null;
        HomePlanetTerrainApplier terrain = null;
        if (planet != null) planet.TryGetComponent(out terrain);
        if (m_GrowthTerrain == terrain) return;
        if (m_GrowthTerrain != null) m_GrowthTerrain.OnGrowthStageChanged -= OnDebugGrowthChanged;
        m_GrowthTerrain = terrain;
        if (m_GrowthTerrain != null) m_GrowthTerrain.OnGrowthStageChanged += OnDebugGrowthChanged;
    }

    void OnDebugGrowthChanged(int stage, int previous) => RefreshGrowthSection();

    void RefreshGrowthSection()
    {
        if (m_GrowthStatus == null) return;
        BindGrowthTerrain();
        string reason = "ホーム惑星の準備を待っています";
        bool ready = m_GrowthTerrain != null && m_GrowthTerrain.CanChangeDebugGrowth(out reason);
        int temporary = m_GrowthTerrain != null ? m_GrowthTerrain.DebugGrowthStageOverride : -1;
        int saved = SaveManager.Instance != null ? SaveManager.Instance.MaxReachedGrowthStage : -1;
        m_GrowthStatus.text = $"表示: {(m_GrowthTerrain != null ? m_GrowthTerrain.CurrentGrowthStage : -1)} / 保存済み最高: {saved}" +
            $" / 一時指定: {(temporary >= 0 ? temporary.ToString() : "なし")}\n" + (ready ? "操作できます" : reason);
        m_GrowthApplyButton.interactable = ready;
        m_GrowthClearButton.interactable = ready && temporary >= 0;
    }

    void ApplyDebugGrowth()
    {
        BindGrowthTerrain();
        if (m_GrowthTerrain != null && !m_GrowthTerrain.TrySetDebugGrowthStage(m_GrowthStageDropdown.value, out var reason))
            Debug.LogWarning($"[DebugTools] 緑化段階を指定できません: {reason}");
        RefreshGrowthSection();
    }

    void ClearDebugGrowth()
    {
        BindGrowthTerrain();
        if (m_GrowthTerrain != null && !m_GrowthTerrain.TryClearDebugGrowthStage(out var reason))
            Debug.LogWarning($"[DebugTools] 緑化段階を通常へ戻せません: {reason}");
        RefreshGrowthSection();
    }

    void OnDestroy()
    {
        if (m_GrowthTerrain != null) m_GrowthTerrain.OnGrowthStageChanged -= OnDebugGrowthChanged;
        if (s_Instance == this) s_Instance = null;
    }

    void BuildStarChipSection()
    {
        AddSectionHeader("StarChip");
        AddLabel("所持チップを設定");
        var row = AddRow();
        m_StarChipInput = AddInputField("10000", row);
        AddButton("設定", row, OnStarChipSetClicked);
    }

    void OnStarChipSetClicked()
    {
        if (!int.TryParse(m_StarChipInput.text, out int value))
        {
            Debug.LogWarning("[DebugTools] 数値を入力してください");
            return;
        }

        var ui = FindAnyObjectByType<UIcanvasCtrl>();
        if (ui == null || ui.DebugPlayerData == null)
        {
            Debug.LogWarning("[DebugTools] UIcanvasCtrl / PlayerData が見つかりません");
            return;
        }

        ui.DebugSetStarChip(value);

        ModelUICameraCtrl cam = CameraManager.Instance != null ? CameraManager.Instance.ModelUICameraCtrl : null;
        if (cam != null)
            cam.SetCurrentChipsHeldValue().Forget();
    }

    // ====================================================================
    //  セクション: ショップ
    // ====================================================================

    void BuildShopSection()
    {
        AddSectionHeader("ショップ");
        AddButton("ラインナップ即時更新", m_Content, () =>
        {
            ShopManager shop = ShopManager.Instance;
            if (shop == null)
            {
                Debug.LogWarning("[DebugTools] ShopManager が見つかりません");
                return;
            }
            shop.DebugForceRefresh();
            Debug.Log("[DebugTools] ショップラインナップを即時更新しました");
        });
    }

    // ====================================================================
    //  セクション: NPC
    // ====================================================================

    void BuildNpcSection()
    {
        AddSectionHeader("NPC");
        AddButton("リスポーンクールダウンスキップ", m_Content, () =>
        {
            var spawner = FindAnyObjectByType<NpcSpawnManager>();
            if (spawner == null)
            {
                Debug.LogWarning("[DebugTools] NpcSpawnManager が見つかりません");
                return;
            }
            spawner.DebugSkipRespawnCooldowns();
        });
    }

    // ====================================================================
    //  セクション: 流星群（空の演出）
    // ====================================================================

    void BuildSkyMeteorSection()
    {
        AddSectionHeader("流星群（空の演出）");
        AddLabel("空を見上げて確認（HomeScene専用）");
        var row = AddRow();
        AddButton("流れ星を発生", row, () =>
        {
            var director = FindAnyObjectByType<SkyMeteorDirector>();
            if (director == null)
            {
                Debug.LogWarning("[DebugTools] SkyMeteorDirector が見つかりません（HomeScene専用）");
                return;
            }
            director.DebugTriggerShootingStar();
            Debug.Log("[DebugTools] 流れ星を発生させました");
        });
        AddButton("流星群を発生", row, () =>
        {
            var director = FindAnyObjectByType<SkyMeteorDirector>();
            if (director == null)
            {
                Debug.LogWarning("[DebugTools] SkyMeteorDirector が見つかりません（HomeScene専用）");
                return;
            }
            director.DebugTriggerShower();
            Debug.Log("[DebugTools] 流星群を発生させました");
        });
    }

    // ====================================================================
    //  UI生成ヘルパー
    // ====================================================================

    // ====================================================================
    //  セクション: 建築オブジェクト（画面中央の対象を測る）
    // ====================================================================

    void BuildBuildObjectSection()
    {
        AddSectionHeader("建築オブジェクト");
        AddLabel("画面中央にある建築オブジェクト");

        m_BuildObjectProbeText = CreateTMPText("BuildObjectProbe", m_Content, TextAlignmentOptions.TopLeft);
        m_BuildObjectProbeText.text     = "（計測待ち）";
        m_BuildObjectProbeText.fontSize = 15f;
        m_BuildObjectProbeText.color    = new Color(0.95f, 0.95f, 0.8f);

        // 行数はモードで変わる。preferredHeight を固定すると溢れた行が下のラベルに重なるので minHeight だけ与える。
        LayoutElement probeLayout = AddLayoutElement(m_BuildObjectProbeText.gameObject, 150f);
        probeLayout.preferredHeight = -1f;

        AddLabel("MeshLod の距離（LODGroup を持たないプレハブ全体に効く）");

        m_MeshLodStartSlider = AddSlider("段を落とし始める距離", 0f, 60f,
            v => { if (m_BrgRenderer != null) m_BrgRenderer.MeshLodStartDistance = v; },
            out m_MeshLodStartValueText);

        m_MeshLodStepSlider = AddSlider("1段落とすごとの距離", 0.1f, 60f,
            v => { if (m_BrgRenderer != null) m_BrgRenderer.MeshLodStepDistance = v; },
            out m_MeshLodStepValueText);

        // 打ち切り距離だけはジョブ入力に焼かれており、変えるたびに NativeArray が作り直される。
        // ドラッグ中に毎フレーム走らせないよう、計測ティックでまとめて適用する。
        m_CullDistanceSlider = AddSlider("打ち切り距離（0で打ち切らない）", 0f, 400f,
            v => m_PendingCullDistance = v,
            out m_CullDistanceValueText);

        AddLabel("※ Play を抜けると値は元に戻ります。決めた数値は Inspector に転記してください");

        AddLabel("右クリック判定ボックスの可視化（水色＝判定ボックス／オレンジ＝いま選ばれる箱）");

        AddToggle("判定ボックスを表示", BuildObjectJudgeBoxOverlay.Enabled, m_Content,
            v => BuildObjectJudgeBoxOverlay.Enabled = v);

        m_JudgeBoxDistanceSlider = AddSlider("表示距離（0で全部・重い）", 0f, 200f,
            v => BuildObjectJudgeBoxOverlay.MaxDistance = v,
            out m_JudgeBoxDistanceValueText);
        m_JudgeBoxDistanceSlider.SetValueWithoutNotify(BuildObjectJudgeBoxOverlay.MaxDistance);

        m_JudgeBoxStatsText = CreateTMPText("JudgeBoxStats", m_Content, TextAlignmentOptions.TopLeft);
        m_JudgeBoxStatsText.text     = "（非表示）";
        m_JudgeBoxStatsText.fontSize = 15f;
        m_JudgeBoxStatsText.color    = new Color(0.95f, 0.95f, 0.8f);
        AddLayoutElement(m_JudgeBoxStatsText.gameObject, 22f);

        AddLabel("※ シーンビュー側は Tools/SpaceCasino/建築の右クリック判定ボックスを表示（Play 不要）");
    }

    /// <summary>
    /// 判定ボックス可視化の更新。
    /// ⚠️ パネルを閉じている間も動かすこと。世界を見るためにパネルを畳んだ瞬間に線が固まると、
    ///    表示しているのが「いまの判定」なのか分からなくなる。
    /// </summary>
    void TickJudgeBoxOverlay()
    {
        m_JudgeBoxOverlayTimer -= Time.unscaledDeltaTime;
        if (m_JudgeBoxOverlayTimer > 0f) return;
        m_JudgeBoxOverlayTimer = 0.1f;

        if (m_ProbePlanetCtrl == null)
        {
            if (m_BrgRenderer == null)
                m_BrgRenderer = FindAnyObjectByType<SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer>();

            if (m_BrgRenderer == null || !m_BrgRenderer.TryGetComponent(out m_ProbePlanetCtrl))
                return;
        }

        Camera camera = Camera.main;
        if (camera == null) return;

        // 「いま選ばれる箱」の判定は UIcanvasCtrl（右クリック選択の本体）に任せる。
        // ここでカーソル位置やレイヤーマスクを組み直すと、強調表示が実際の選択とずれる。
        BuildObjectJudgeBoxOverlay.Tick(m_ProbePlanetCtrl, camera);

        if (m_JudgeBoxDistanceValueText != null)
        {
            m_JudgeBoxDistanceValueText.text = BuildObjectJudgeBoxOverlay.MaxDistance > 0f
                ? $"{BuildObjectJudgeBoxOverlay.MaxDistance:0.0} m"
                : "全部";
        }

        if (m_JudgeBoxStatsText != null)
        {
            m_JudgeBoxStatsText.text =
                $"箱 {BuildObjectJudgeBoxOverlay.DrawnBoxCount} 個 / 設置物 {BuildObjectJudgeBoxOverlay.TotalObjectCount} 個"
                + (BuildObjectJudgeBoxOverlay.Truncated ? "（上限で打ち切り）" : string.Empty);
        }
    }

    /// <summary>
    /// 画面中央の建築オブジェクトを求めて表示を更新する。
    /// ⚠️ 対象の決定は右クリック選択と同じ共通処理（<see cref="BuildObjectSelection"/>）へ委譲する。
    ///    設置物のコライダーへのレイではなく<b>選択判定ボックス</b>（配置判定ボックスとは別物）との交差で決まる。
    ///    設置物のコライダーは惑星を貫通して裏側まで拾ううえ、NPC接近用の巨大トリガーにも当たるため当てにならない。
    ///    レイを撃つのは惑星のコライダーだけで、これは遮蔽（地表より奥を捨てる）の判定にのみ使う。
    ///    ただし本家と違い「配置中・移動中のオブジェクトの除外」は持たない（このパネルからは参照できないため）。
    /// </summary>
    void RefreshBuildObjectProbe()
    {
        if (m_BuildObjectProbeText == null) return;

        // 設置物の走査になるので毎フレームは回さない
        m_ProbeTimer -= Time.unscaledDeltaTime;
        if (m_ProbeTimer > 0f) return;
        m_ProbeTimer = 0.1f;

        if (m_BrgRenderer == null)
        {
            m_BrgRenderer = FindAnyObjectByType<SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer>();

            // 別インスタンスに張り替わったらスライダーも合わせ直す（シーン往復でつまみと数値がずれるため）
            m_SlidersSynced = false;
            m_ProbePlanetCtrl = null;
        }

        if (m_BrgRenderer == null)
        {
            m_BuildObjectProbeText.text = "BuildObjectBrgRenderer が見つかりません（ホーム惑星のシーンで開いてください）";
            return;
        }

        if (m_ProbePlanetCtrl == null && !m_BrgRenderer.TryGetComponent(out m_ProbePlanetCtrl))
        {
            m_BuildObjectProbeText.text = "PlanetCtrl が取得できません（BuildObjectBrgRenderer と同じ GameObject にありません）";
            return;
        }

        // スライダーの初期値合わせは1回だけ。毎回書き戻すとドラッグ中の値と取り合いになる。
        if (!m_SlidersSynced)
        {
            m_MeshLodStartSlider?.SetValueWithoutNotify(m_BrgRenderer.MeshLodStartDistance);
            m_MeshLodStepSlider?.SetValueWithoutNotify(m_BrgRenderer.MeshLodStepDistance);
            m_CullDistanceSlider?.SetValueWithoutNotify(m_BrgRenderer.DefaultCullDistance);
            m_PendingCullDistance = -1f;
            m_SlidersSynced = true;
        }

        if (m_PendingCullDistance >= 0f)
        {
            m_BrgRenderer.DefaultCullDistance = m_PendingCullDistance;
            m_PendingCullDistance = -1f;
        }

        Camera camera = Camera.main;
        if (camera == null)
        {
            m_BuildObjectProbeText.text = "Camera.main が見つかりません";
            return;
        }

        SyncSliderValueTexts();

        Ray ray = camera.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f));
        GameObject target = FindBuildObjectUnderRay(ray);
        if (target == null)
        {
            m_BuildObjectProbeText.text = "対象なし（画面中央に建築オブジェクトがありません）";
            return;
        }

        if (!m_BrgRenderer.TryProbeLod(target, camera,
                out SpaceCasino.PlanetEnvironment.BuildObjectBrgRenderer.LodProbe probe))
        {
            m_BuildObjectProbeText.text =
                $"{target.name}\nBRG に登録されていません（選択中などで GameObject 描画に戻っている可能性があります）";
            return;
        }

        m_ProbeBuilder.Clear();
        m_ProbeBuilder.AppendLine(probe.ObjectName);
        m_ProbeBuilder.AppendLine($"距離 {probe.Distance:0.0} m   スケール {probe.Scale:0.###}");

        string levelText;
        if (probe.CulledByFrustum) levelText = "描画なし（視錐台の外）";
        else if (probe.CulledByFarStride) levelText = "描画なし（遠景モードの一律間引き）";
        else if (probe.CulledByThinning) levelText = "描画なし（地平線の間引き）";
        else if (probe.Level < 0)
        {
            levelText = probe.Mode == SpaceCasino.PlanetEnvironment.BuildObjectBrgCatalog.LodMode.Explicit
                ? "描画なし（LODGroup の最終段の境界より遠い）"
                : "描画なし（打ち切り距離の外）";
        }
        else levelText = $"{probe.Level} / {probe.LevelCount - 1}";
        m_ProbeBuilder.AppendLine($"モード {probe.Mode}   段 {levelText}");

        if (probe.Boundaries != null && probe.Boundaries.Length > 0)
        {
            m_ProbeBuilder.Append("段の境界 ");
            for (int i = 0; i < probe.Boundaries.Length; i++)
            {
                if (i > 0) m_ProbeBuilder.Append(" / ");
                m_ProbeBuilder.Append(probe.Boundaries[i].ToString("0.0"));
            }
            m_ProbeBuilder.AppendLine(" m");
        }

        if (probe.CullDistance > 0f)
            m_ProbeBuilder.AppendLine($"打ち切り {probe.CullDistance:0.0} m");

        // 遠景モードでは地平線間引き自体が走らないので、そのときは出さない
        if (probe.DeathDistance > 0f)
            m_ProbeBuilder.AppendLine($"地平線で消える距離 {probe.DeathDistance:0.0} m");

        m_ProbeBuilder.Append($"カメラ地表高 {probe.CameraHeight:0.0} m   lodBias {QualitySettings.lodBias:0.00}");
        m_ProbeBuilder.Append($"   プロファイル {probe.Profile}");
        if (probe.IsFarView)
            m_ProbeBuilder.Append("／遠景ビュー（打ち切りなし・lodBias不使用・下のスライダーは無効）");

        m_BuildObjectProbeText.text = m_ProbeBuilder.ToString();
    }

    /// <summary>
    /// レイの軸からこの距離より外れた設置物は、判定ボックスを作らずに捨てる。
    /// ⚠️ 比較に使うのは設置物のピボット（接地点）だが、判定ボックスはそこから大きく離れた位置にある。
    ///    ピボットからボックス最遠点までのワールド距離は実データで Drum 8.62m / 鳥居の梁 7.10m /
    ///    街灯の笠 5.12m（プレハブのルートスケール適用後の値。ローカル値で見ると倍近くになるので注意）。
    ///    狙った物が落ちないよう、その最大値より十分大きく取ること。
    ///    小さくすると「笠や梁を狙うと対象なしになる」壊れ方をする。
    /// </summary>
    const float PROBE_LATERAL_TOLERANCE = 20f;

    GameObject FindBuildObjectUnderRay(Ray ray)
    {
        if (m_ProbePlanetCtrl == null) return null;

        // 判定は右クリック選択と同じ共通処理へ委譲する。ここで別実装を持つと
        // 「パネルが指している物」と「右クリックで選ばれる物」が食い違う。
        // ⚠️ マスクは惑星のレイヤーだけに絞ること。全レイヤーにすると狙っている設置物自身・草・NPC の
        //    コライダーに当たって打ち切り距離が手前へ縮み、狙った物が候補から落ちる。
        int planetMask = 1 << m_ProbePlanetCtrl.gameObject.layer;

        return BuildObjectSelection.TryResolve(m_ProbePlanetCtrl, ray, planetMask, null, null,
            PROBE_LATERAL_TOLERANCE, out BuildObjectSelection.Hit hit)
            ? hit.Object
            : null;
    }

    void SyncSliderValueTexts()
    {
        if (m_BrgRenderer == null) return;
        if (m_MeshLodStartValueText != null) m_MeshLodStartValueText.text = $"{m_BrgRenderer.MeshLodStartDistance:0.0} m";
        if (m_MeshLodStepValueText != null) m_MeshLodStepValueText.text = $"{m_BrgRenderer.MeshLodStepDistance:0.0} m";
        if (m_CullDistanceValueText != null) m_CullDistanceValueText.text = $"{m_BrgRenderer.DefaultCullDistance:0.0} m";
    }

    // ====================================================================

    TextMeshProUGUI CreateTMPText(string name, Transform parent, TextAlignmentOptions align)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var t = go.AddComponent<TextMeshProUGUI>();
        if (m_Font != null) t.font = m_Font;
        t.alignment     = align;
        t.fontSize      = 18f;
        t.color         = Color.white;
        t.raycastTarget = false;
        t.overflowMode  = TextOverflowModes.Overflow;
        return t;
    }

    void AddSectionHeader(string title)
    {
        var t = CreateTMPText($"Section_{title}", m_Content, TextAlignmentOptions.MidlineLeft);
        t.text      = $"■ {title}";
        t.fontStyle = FontStyles.Bold;
        t.fontSize  = 20f;
        t.color     = new Color(0.5f, 0.9f, 1f);
        AddLayoutElement(t.gameObject, 30f);
    }

    TextMeshProUGUI AddLabel(string text)
    {
        var t = CreateTMPText("Label", m_Content, TextAlignmentOptions.MidlineLeft);
        t.text      = text;
        t.fontSize  = 16f;
        t.fontStyle = FontStyles.Bold;
        t.color     = new Color(0.85f, 0.85f, 0.85f);
        AddLayoutElement(t.gameObject, 24f);
        return t;
    }

    RectTransform AddRow(Transform parent = null)
    {
        var go = new GameObject("Row", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        go.transform.SetParent(parent != null ? parent : m_Content, false);
        var hlg = go.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = 6f;
        hlg.childControlWidth      = true;
        hlg.childControlHeight     = true;
        hlg.childForceExpandWidth  = true;
        hlg.childForceExpandHeight = true;
        AddLayoutElement(go, 36f);
        return (RectTransform)go.transform;
    }

    static LayoutElement AddLayoutElement(GameObject go, float height)
    {
        if (!go.TryGetComponent<LayoutElement>(out var le))
            le = go.AddComponent<LayoutElement>();
        le.minHeight       = height;
        le.preferredHeight = height;
        return le;
    }

    Button AddButton(string label, Transform parent, UnityAction onClick)
    {
        var go = new GameObject("Button", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        go.GetComponent<Image>().color = new Color(0.22f, 0.36f, 0.55f, 1f);
        go.GetComponent<Button>().onClick.AddListener(onClick);

        var t = CreateTMPText("Text", go.transform, TextAlignmentOptions.Center);
        t.text     = label;
        t.fontSize = 17f;
        var tRt = t.rectTransform;
        tRt.anchorMin = Vector2.zero;
        tRt.anchorMax = Vector2.one;
        tRt.offsetMin = new Vector2(4f, 0f);
        tRt.offsetMax = new Vector2(-4f, 0f);

        AddLayoutElement(go, 34f);
        return go.GetComponent<Button>();
    }

    /// <summary>ラベル・スライダー・現在値の3列を1行にまとめる。値は valueText に毎回書き込む。</summary>
    Slider AddSlider(string label, float min, float max, UnityAction<float> onChanged, out TextMeshProUGUI valueText)
    {
        valueText = null;
        RectTransform row = AddRow();

        var caption = CreateTMPText("Label", row, TextAlignmentOptions.MidlineLeft);
        caption.text     = label;
        caption.fontSize = 15f;
        AddLayoutElement(caption.gameObject, 30f).flexibleWidth = 1.2f;

        var sliderGo = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
        sliderGo.transform.SetParent(row, false);
        AddLayoutElement(sliderGo, 30f).flexibleWidth = 1.6f;

        var background = new GameObject("Background", typeof(RectTransform), typeof(Image));
        background.transform.SetParent(sliderGo.transform, false);
        if (background.TryGetComponent<Image>(out Image backgroundImage))
            backgroundImage.color = new Color(0.22f, 0.22f, 0.24f, 1f);
        var backgroundRt = (RectTransform)background.transform;
        backgroundRt.anchorMin = new Vector2(0f, 0.3f);
        backgroundRt.anchorMax = new Vector2(1f, 0.7f);
        backgroundRt.offsetMin = Vector2.zero;
        backgroundRt.offsetMax = Vector2.zero;

        var fillArea = new GameObject("FillArea", typeof(RectTransform));
        fillArea.transform.SetParent(sliderGo.transform, false);
        var fillAreaRt = (RectTransform)fillArea.transform;
        fillAreaRt.anchorMin = new Vector2(0f, 0.3f);
        fillAreaRt.anchorMax = new Vector2(1f, 0.7f);
        fillAreaRt.offsetMin = Vector2.zero;
        fillAreaRt.offsetMax = Vector2.zero;

        var fill = new GameObject("Fill", typeof(RectTransform), typeof(Image));
        fill.transform.SetParent(fillArea.transform, false);
        if (fill.TryGetComponent<Image>(out Image fillImage))
            fillImage.color = new Color(0.30f, 0.55f, 0.80f, 1f);
        var fillRt = (RectTransform)fill.transform;
        fillRt.anchorMin = Vector2.zero;
        fillRt.anchorMax = Vector2.one;
        fillRt.offsetMin = Vector2.zero;
        fillRt.offsetMax = Vector2.zero;

        const float handleWidth = 14f;

        var handleArea = new GameObject("HandleArea", typeof(RectTransform));
        handleArea.transform.SetParent(sliderGo.transform, false);
        var handleAreaRt = (RectTransform)handleArea.transform;
        handleAreaRt.anchorMin = Vector2.zero;
        handleAreaRt.anchorMax = Vector2.one;

        // 両端でハンドルが半分はみ出さないよう、標準の Slider と同じくハンドル幅の半分を内側に寄せる
        handleAreaRt.offsetMin = new Vector2(handleWidth * 0.5f, 0f);
        handleAreaRt.offsetMax = new Vector2(-handleWidth * 0.5f, 0f);

        var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
        handle.transform.SetParent(handleArea.transform, false);
        if (!handle.TryGetComponent<Image>(out Image handleImage)) return null;
        handleImage.color = new Color(0.85f, 0.85f, 0.85f, 1f);
        var handleRt = (RectTransform)handle.transform;
        handleRt.sizeDelta = new Vector2(handleWidth, 0f);

        if (!sliderGo.TryGetComponent<Slider>(out Slider slider)) return null;
        slider.fillRect      = fillRt;
        slider.handleRect    = handleRt;
        slider.targetGraphic = handleImage;
        slider.direction     = Slider.Direction.LeftToRight;
        slider.minValue      = min;
        slider.maxValue      = max;
        slider.wholeNumbers  = false;
        slider.SetValueWithoutNotify(min);

        valueText = CreateTMPText("Value", row, TextAlignmentOptions.MidlineRight);
        valueText.text     = "-";
        valueText.fontSize = 15f;

        // 幅を固定しないと、表示桁数が変わるたびに行が組み直されてハンドルが揺れる
        LayoutElement valueLayout = AddLayoutElement(valueText.gameObject, 30f);
        valueLayout.flexibleWidth  = 0f;
        valueLayout.preferredWidth = 70f;
        valueLayout.minWidth       = 70f;

        if (onChanged != null)
            slider.onValueChanged.AddListener(onChanged);

        return slider;
    }

    Toggle AddToggle(string label, bool initial, Transform parent, UnityAction<bool> onChanged)
    {
        var go = new GameObject("Toggle", typeof(RectTransform), typeof(Toggle));
        go.transform.SetParent(parent, false);
        var toggle = go.GetComponent<Toggle>();

        var bg = new GameObject("Background", typeof(RectTransform), typeof(Image));
        bg.transform.SetParent(go.transform, false);
        var bgImg = bg.GetComponent<Image>();
        bgImg.color = new Color(0.25f, 0.25f, 0.27f, 1f);
        var bgRt = (RectTransform)bg.transform;
        bgRt.anchorMin        = new Vector2(0f, 0.5f);
        bgRt.anchorMax        = new Vector2(0f, 0.5f);
        bgRt.sizeDelta        = new Vector2(22f, 22f);
        bgRt.anchoredPosition = new Vector2(13f, 0f);

        var check = new GameObject("Checkmark", typeof(RectTransform), typeof(Image));
        check.transform.SetParent(bg.transform, false);
        var checkImg = check.GetComponent<Image>();
        checkImg.color = new Color(0.4f, 0.9f, 0.4f, 1f);
        var checkRt = (RectTransform)check.transform;
        checkRt.anchorMin = Vector2.zero;
        checkRt.anchorMax = Vector2.one;
        checkRt.offsetMin = new Vector2(3f, 3f);
        checkRt.offsetMax = new Vector2(-3f, -3f);

        var t = CreateTMPText("Label", go.transform, TextAlignmentOptions.MidlineLeft);
        t.text     = label;
        t.fontSize = 16f;
        var tRt = t.rectTransform;
        tRt.anchorMin = new Vector2(0f, 0f);
        tRt.anchorMax = new Vector2(1f, 1f);
        tRt.offsetMin = new Vector2(30f, 0f);
        tRt.offsetMax = new Vector2(-4f, 0f);

        toggle.targetGraphic = bgImg;
        toggle.graphic       = checkImg;
        toggle.isOn          = initial;
        if (onChanged != null)
            toggle.onValueChanged.AddListener(onChanged);

        AddLayoutElement(go, 28f);
        return toggle;
    }

    TMP_InputField AddInputField(string initial, Transform parent)
    {
        // TMP_InputField は OnEnable 時に textComponent 未設定だと例外を出すため、
        // 非アクティブで組み立ててから有効化する。
        var go = new GameObject("InputField", typeof(RectTransform));
        go.SetActive(false);
        go.transform.SetParent(parent, false);
        go.AddComponent<Image>().color = new Color(0.15f, 0.15f, 0.17f, 1f);
        var input = go.AddComponent<TMP_InputField>();

        var textArea = new GameObject("Text Area", typeof(RectTransform), typeof(RectMask2D));
        textArea.transform.SetParent(go.transform, false);
        var taRt = (RectTransform)textArea.transform;
        taRt.anchorMin = Vector2.zero;
        taRt.anchorMax = Vector2.one;
        taRt.offsetMin = new Vector2(8f, 4f);
        taRt.offsetMax = new Vector2(-8f, -4f);

        var placeholder = CreateTMPText("Placeholder", textArea.transform, TextAlignmentOptions.MidlineLeft);
        placeholder.text     = "...";
        placeholder.color    = new Color(1f, 1f, 1f, 0.4f);
        placeholder.fontSize = 17f;
        StretchToParent(placeholder.rectTransform);

        var text = CreateTMPText("Text", textArea.transform, TextAlignmentOptions.MidlineLeft);
        text.fontSize = 17f;
        StretchToParent(text.rectTransform);

        input.textViewport  = taRt;
        input.textComponent = text;
        input.placeholder   = placeholder;
        input.contentType   = TMP_InputField.ContentType.IntegerNumber;
        input.text          = initial;

        go.SetActive(true);
        AddLayoutElement(go, 34f);
        return input;
    }

    static void StretchToParent(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }

    /// <summary>
    /// TMP_Dropdown をコードのみで構築する。生成中は Awake を走らせないよう非アクティブで組み立て、
    /// 全参照を接続してから有効化する。
    /// </summary>
    TMP_Dropdown CreateDropdown(Transform parent, List<string> options, int value, UnityAction<int> onChanged)
    {
        var root = new GameObject("Dropdown", typeof(RectTransform));
        root.SetActive(false);
        root.transform.SetParent(parent, false);
        var rootImg = root.AddComponent<Image>();
        rootImg.color = new Color(0.16f, 0.16f, 0.18f, 1f);
        var dd = root.AddComponent<TMP_Dropdown>();
        AddLayoutElement(root, 32f);

        // キャプション
        var caption = CreateTMPText("Label", root.transform, TextAlignmentOptions.MidlineLeft);
        caption.fontSize = 16f;
        var captionRt = caption.rectTransform;
        captionRt.anchorMin = Vector2.zero;
        captionRt.anchorMax = Vector2.one;
        captionRt.offsetMin = new Vector2(8f, 1f);
        captionRt.offsetMax = new Vector2(-22f, -1f);

        // 矢印
        var arrow = new GameObject("Arrow", typeof(RectTransform), typeof(Image));
        arrow.transform.SetParent(root.transform, false);
        arrow.GetComponent<Image>().color = new Color(0.8f, 0.8f, 0.8f, 1f);
        var arrowRt = (RectTransform)arrow.transform;
        arrowRt.anchorMin        = new Vector2(1f, 0.5f);
        arrowRt.anchorMax        = new Vector2(1f, 0.5f);
        arrowRt.sizeDelta        = new Vector2(12f, 12f);
        arrowRt.anchoredPosition = new Vector2(-12f, 0f);

        // テンプレート（ドロップダウンリスト）
        var template = new GameObject("Template", typeof(RectTransform), typeof(Image), typeof(ScrollRect));
        template.transform.SetParent(root.transform, false);
        template.GetComponent<Image>().color = new Color(0.1f, 0.1f, 0.12f, 1f);
        var templateRt = (RectTransform)template.transform;
        templateRt.anchorMin        = new Vector2(0f, 0f);
        templateRt.anchorMax        = new Vector2(1f, 0f);
        templateRt.pivot            = new Vector2(0.5f, 1f);
        templateRt.anchoredPosition = new Vector2(0f, 2f);
        templateRt.sizeDelta        = new Vector2(0f, 170f);

        var viewport = new GameObject("Viewport", typeof(RectTransform), typeof(Image), typeof(Mask));
        viewport.transform.SetParent(template.transform, false);
        viewport.GetComponent<Image>().color = Color.white;
        viewport.GetComponent<Mask>().showMaskGraphic = false;
        var vpRt = (RectTransform)viewport.transform;
        vpRt.anchorMin = Vector2.zero;
        vpRt.anchorMax = Vector2.one;
        vpRt.offsetMin = Vector2.zero;
        vpRt.offsetMax = Vector2.zero;
        vpRt.pivot     = new Vector2(0f, 1f);

        var content = new GameObject("Content", typeof(RectTransform));
        content.transform.SetParent(viewport.transform, false);
        var contentRt = (RectTransform)content.transform;
        contentRt.anchorMin = new Vector2(0f, 1f);
        contentRt.anchorMax = new Vector2(1f, 1f);
        contentRt.pivot     = new Vector2(0.5f, 1f);
        contentRt.sizeDelta = new Vector2(0f, 28f);

        var item = new GameObject("Item", typeof(RectTransform), typeof(Toggle));
        item.transform.SetParent(content.transform, false);
        var itemToggle = item.GetComponent<Toggle>();
        var itemRt = (RectTransform)item.transform;
        itemRt.anchorMin = new Vector2(0f, 0.5f);
        itemRt.anchorMax = new Vector2(1f, 0.5f);
        itemRt.sizeDelta = new Vector2(0f, 28f);

        var itemBg = new GameObject("Item Background", typeof(RectTransform), typeof(Image));
        itemBg.transform.SetParent(item.transform, false);
        var itemBgImg = itemBg.GetComponent<Image>();
        itemBgImg.color = new Color(0.18f, 0.18f, 0.2f, 1f);
        var itemBgRt = (RectTransform)itemBg.transform;
        itemBgRt.anchorMin = Vector2.zero;
        itemBgRt.anchorMax = Vector2.one;
        itemBgRt.sizeDelta = Vector2.zero;

        var itemCheck = new GameObject("Item Checkmark", typeof(RectTransform), typeof(Image));
        itemCheck.transform.SetParent(item.transform, false);
        var itemCheckImg = itemCheck.GetComponent<Image>();
        itemCheckImg.color = new Color(0.4f, 0.8f, 1f, 1f);
        var itemCheckRt = (RectTransform)itemCheck.transform;
        itemCheckRt.anchorMin        = new Vector2(0f, 0.5f);
        itemCheckRt.anchorMax        = new Vector2(0f, 0.5f);
        itemCheckRt.sizeDelta        = new Vector2(14f, 14f);
        itemCheckRt.anchoredPosition = new Vector2(11f, 0f);

        var itemLabel = CreateTMPText("Item Label", item.transform, TextAlignmentOptions.MidlineLeft);
        itemLabel.fontSize = 16f;
        var itemLabelRt = itemLabel.rectTransform;
        itemLabelRt.anchorMin = Vector2.zero;
        itemLabelRt.anchorMax = Vector2.one;
        itemLabelRt.offsetMin = new Vector2(26f, 1f);
        itemLabelRt.offsetMax = new Vector2(-8f, -1f);

        itemToggle.targetGraphic = itemBgImg;
        itemToggle.graphic       = itemCheckImg;
        itemToggle.isOn          = true;

        var scroll = template.GetComponent<ScrollRect>();
        scroll.content       = contentRt;
        scroll.viewport      = vpRt;
        scroll.horizontal    = false;
        scroll.vertical      = true;
        scroll.movementType  = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 24f;

        template.SetActive(false);

        dd.template      = templateRt;
        dd.captionText   = caption;
        dd.itemText      = itemLabel;
        dd.targetGraphic = rootImg;
        dd.ClearOptions();
        dd.AddOptions(options);
        dd.value = options.Count > 0 ? Mathf.Clamp(value, 0, options.Count - 1) : 0;
        if (onChanged != null)
            dd.onValueChanged.AddListener(onChanged);

        root.SetActive(true);
        dd.RefreshShownValue();
        return dd;
    }
}
#endif
