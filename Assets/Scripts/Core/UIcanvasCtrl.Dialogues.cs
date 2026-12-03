using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.Network;
using SpaceCasino.PlanetEnvironment;
using System;
using System.Collections.Generic;
using System.Threading;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Sequence = DG.Tweening.Sequence;

public partial class UIcanvasCtrl : MonoBehaviour
{
    Tween m_LetterboxTween;

    /// <summary>漂流スターチップの管理役のキャッシュ。<see cref="ResolveStarChipDrift"/> 専用。</summary>
    StarChipDrift m_StarChipDrift;

    /// <summary>NPC会話の未読抽選と既読状態を、このUIの生存期間中保持する。</summary>
    NpcDialogueProgress m_NpcDialogueProgress;

    /// <summary>現在の台本を選んだ段階。先頭行の既読化まで同じプールを指すために保持する。</summary>
    int m_CurrentNpcDialogueStage;

    [Header("ショップ購入先（マルチプレイゲスト）")]
    [SerializeField] GameObject m_ShopDestinationRoot;
    [SerializeField] Toggle m_ShopUseHereToggle;
    [SerializeField] Toggle m_ShopCarryHomeToggle;
    [SerializeField] TMP_Text m_ShopCarryHomeRemainingText;

    bool m_ShopCarryHomeSelected;
    CancellationTokenSource m_ShopRefreshDisplayCts;

    /// <summary>
    /// 採掘場のウィンドウを開くときの関数
    /// </summary>
    public void EnterMiningDialogue_Event()
    {
        EnterMiningDialogue().Forget();
    }

    public async UniTaskVoid EnterMiningDialogue()
    {
        if (StartScene.IsAnimation) return;
        // オブジェクト移動中は開かない
        if (onBuildMode) return;

        if (!PrepareServiceDialogue(true)) return;

        if (m_IsShowMiningDialogue)
        {
            OnGameplayMenuUiOpened(m_MiningGroup.MiningDialogueRoot);
            return;
        }

        m_MiningDialogueCts?.Cancel();
        m_MiningDialogueCts?.Dispose();
        m_MiningDialogueCts = new CancellationTokenSource();

        if (m_MiningGroup.MiningDialogueParent != null)
        {
            m_MiningGroup.MiningDialogueParent.anchoredPosition = ServicePosition(true, false);
        }

        // 閉じアニメ完了時に無効化したRectMask2Dを再有効化する
        SetDialogueRectMasksEnabled(m_MiningGroup.MiningDialogueParent, true);

        try
        {
            // ホバー待機はタブが担当する。ラジアルとメニューからは即時に開く。
            await UniTask.CompletedTask;

            m_MiningGroup.MiningDialogueParent.DOKill();
            _ = m_MiningGroup.MiningDialogueParent
                .DOAnchorPos(ServicePosition(true, true), m_MiningGroup.MiningDialogueOpenDelay)
                .SetEase(Ease.OutQuad).SetLink(m_MiningGroup.MiningDialogueParent.gameObject);

            SE_InGameDialogueEnter();
            m_IsShowMiningDialogue = true;
            RefreshMockBHudPresentation();
            UpdateServiceTutorialSuppression();
            InvalidateNavigationTargetCache();
            OnGameplayMenuUiOpened(m_MiningGroup.MiningDialogueRoot);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (m_MiningDialogueCts != null && !m_MiningDialogueCts.IsCancellationRequested)
            {
                m_MiningDialogueCts.Dispose();
                m_MiningDialogueCts = null;
            }
        }
    }

    public void HideMiningDialogue()
    {
        if (!m_IsShowMiningDialogue) return;
        if (Time.frameCount == m_ServiceOpenedFrame) return;

        if (WasCancelPressedThisFrame())
        {
            CloseMiningDialogue();
            TryRestoreHomeCameraAfterSlideUiEscAsync().Forget();
            return;
        }

        if (WasPointerInteractPressedThisFrame())
        {
            if (WasPointerPressedOutsideDialogue(m_MiningGroup.MiningDialogueParent))
                CloseMiningDialogue();
            return;
        }

        if (WasPointerInteractPressedThisFrame())
        {
            Vector2 mousePosition = ReadUiScreenPosition();

            // EventSystemを使ってUI要素のヒットテストを行う
            UnityEngine.EventSystems.PointerEventData pointerData = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
            {
                position = mousePosition
            };

            var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);

            bool clickedOnDialogue = false;
            foreach (var result in results)
            {
                // BuildDialogueParentまたはその子要素がヒットしたかチェック
                if (result.gameObject.transform.IsChildOf(m_MiningGroup.MiningDialogueParent) ||
                    result.gameObject.transform == m_MiningGroup.MiningDialogueParent)
                {
                    clickedOnDialogue = true;
                    break;
                }
            }

            if (!clickedOnDialogue)
            {
                // 隠しアニメーション
                m_MiningGroup.MiningDialogueParent
                    .DOAnchorPos(m_MiningGroup.MiningDialogueStartPosition, m_MiningGroup.MiningDialogueOpenDelay)
                    .SetEase(Ease.OutQuad);
                m_IsShowMiningDialogue = false;
            }
        }
    }

    /// <summary>
    /// 捕獲済みNPCの採掘ステータス行をすべて再生成し、採掘進行を復元する。
    /// </summary>
    public void RebuildMineStatusList()
    {
        if (m_MiningGroup.MineStatusPrefab == null || m_MiningGroup.MineStatusListParent == null) return;

        // 既存の行を破棄
        foreach (var ctrl in m_MineStatusList)
        {
            if (ctrl == null) continue;

            ctrl.PrepareForDestroy();
            ctrl.gameObject.SetActive(false);
            Destroy(ctrl.gameObject);
        }
        m_MineStatusList.Clear();

        var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
        if (registry == null) return;

        // 採掘復元中のセーブ処理が未登録種を追加するため、列挙対象を固定する。
        var npcSnapshot = new List<SpaceCasino.NPC.NpcRuntimeData>(registry.GetAllData().Values);
        foreach (var runtime in npcSnapshot)
        {
            if (runtime.CaptureCount <= 0) continue;

            var npcDataSO = NpcSpawnManager.Instance != null
                ? NpcSpawnManager.Instance.GetNpcData(runtime.NpcId)
                : null;

            var go = Instantiate(m_MiningGroup.MineStatusPrefab, m_MiningGroup.MineStatusListParent);
            var ctrl = go.GetComponent<MineStatusCtrl>();
            if (ctrl == null) continue;

            ctrl.Setup(runtime, npcDataSO, m_MiningGroup.Phase1_MiningSite, m_PlayerData, m_CurrentLanguage);
            ctrl.OnMiningCompleted += OnRowMiningCompleted;
            ctrl.OnSelected += ShowMiningDetail;
            ctrl.RestoreOrApply();

            m_MineStatusList.Add(ctrl);
        }

        ApplyMineStatusText();

        // 行を再生成したため、破棄済みの行への選択参照を捨ててカルテを未選択状態に戻す
        ShowMiningDetailPlaceholder();
        m_MiningSideLayout?.RefreshRows();
        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// NpcDataRegistry のデータが変更された際（捕獲時など）に呼ばれる。
    /// メインスレッド上での呼び出しが保証されているため、そのまま UI を再構築する。
    /// </summary>
    private void OnNpcDataChanged(System.Collections.Generic.IReadOnlyDictionary<string, SpaceCasino.NPC.NpcRuntimeData> _)
    {
        RebuildMineStatusList();
    }

    private void OnRowMiningCompleted(MineStatusCtrl row, int chipDelta)
    {
        ApplyChipsHeldUI();
        ApplyMineStatusText();
        // 選択中の行が完了した場合、DetailGroup の稼働限界を即時更新する
        if (m_SelectedMineStatus == row)
            UpdateDetailLifespan(row);
    }

    /// <summary>
    /// MineStatus 行が選択されたときに DetailGroup を更新する。
    /// </summary>
    private void ShowMiningDetail(MineStatusCtrl ctrl)
    {
        m_SelectedMineStatus = ctrl;

        var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
        var runtime = registry?.GetOrCreate(ctrl.NpcId);
        SpaceCasino.UI.TutorialFlow.ViewedStaff(ctrl.NpcId);
        var npcDataSO = NpcSpawnManager.Instance != null
            ? NpcSpawnManager.Instance.GetNpcData(ctrl.NpcId)
            : null;
        int langIndex = (int)m_CurrentLanguage;

        // B-0: 労働者名
        if (m_MiningGroup.DetailWorkerNameTMP != null)
            m_MiningGroup.DetailWorkerNameTMP.text = runtime != null && runtime.StaffRegistrationNumber > 0
                ? $"No. {runtime.StaffRegistrationNumber:0000}"
                : npcDataSO != null
                ? npcDataSO.GetDisplayName(langIndex)
                : ctrl.NpcId;

        // B-1: 労働者のセリフ
        if (m_MiningGroup.DetailWorkerDialogueTMP != null)
        {
            string line = string.Empty;
            bool hasLine = SpaceCasino.NPC.NpcLines.TryResolveSpecies(ctrl.NpcId, out var species)
                && SpaceCasino.NPC.NpcLines.TryDrawMining(species, m_CurrentLanguage, out line);
            m_MiningGroup.DetailWorkerDialogueTMP.text = hasLine
                ? line : (npcDataSO != null ? npcDataSO.GetMiningDialogue(langIndex) : string.Empty);
        }

        // B-2: 推定稼働限界（初回表示）
        UpdateDetailLifespan(ctrl);

        // B-3: 罪状
        if (m_MiningGroup.DetailCrimeTMP != null && SaveManager.Instance != null &&
            SaveManager.Instance.StoryStageIndex >= 4)
        {
            m_MiningGroup.DetailCrimeTMP.text = string.Empty;
        }
        else if (m_MiningGroup.DetailCrimeTMP != null && runtime != null && m_MiningGroup.CrimeTextData != null)
        {
            string crimeBody = m_MiningGroup.CrimeTextData.GetText(runtime.CrimeTextIndex, langIndex);
            string crimeLabel = m_MiningGroup.CrimeLabelText != null
                ? m_MiningGroup.CrimeLabelText.GetText(m_CurrentLanguage)
                : "罪状";
            m_MiningGroup.DetailCrimeTMP.text = $"{crimeLabel}\n「{crimeBody}」";
        }

        // 台帳の選択反転とカルテ側採掘ボタンを同期する
        ApplyMiningSelectionToRows();
        UpdateDetailActionButton(ctrl);
    }

    /// <summary>選択中の行だけを反転表示にする（台帳方式の選択同期）。</summary>
    void ApplyMiningSelectionToRows()
    {
        foreach (MineStatusCtrl row in m_MineStatusList)
        {
            if (row != null)
                row.SetRowSelected(row == m_SelectedMineStatus);
        }
    }

    /// <summary>
    /// カルテを未選択状態（プレースホルダ）にする。
    /// 常設ペインのため非表示にはせず、採掘ボタンだけを無効化する。
    /// </summary>
    void ShowMiningDetailPlaceholder()
    {
        m_SelectedMineStatus = null;
        ApplyMiningSelectionToRows();

        if (m_MiningGroup.DetailWorkerNameTMP != null)
            m_MiningGroup.DetailWorkerNameTMP.text = string.Empty;
        if (m_MiningGroup.DetailWorkerDialogueTMP != null)
            m_MiningGroup.DetailWorkerDialogueTMP.text =
                GetLocalizedCasinoText(m_MiningSelectPromptText, "作業員を選択してください");
        if (m_MiningGroup.DetailLifespanTMP != null)
            m_MiningGroup.DetailLifespanTMP.text = string.Empty;
        if (m_MiningGroup.DetailCrimeTMP != null)
            m_MiningGroup.DetailCrimeTMP.text = string.Empty;

        if (m_MiningGroup.DetailActionButton != null)
            m_MiningGroup.DetailActionButton.interactable = false;
        if (m_MiningGroup.DetailActionLabelTMP != null && m_MiningGroup.DetailStartLabelText != null)
            m_MiningGroup.DetailActionLabelTMP.text = m_MiningGroup.DetailStartLabelText.GetText(m_CurrentLanguage);
    }

    /// <summary>
    /// カルテ側の採掘開始ボタンを選択中の作業員の状態に同期する。
    /// 行内ボタンと同じ文法（開始＝有効／採掘中・自動採掘中＝無効）。
    /// </summary>
    void UpdateDetailActionButton(MineStatusCtrl ctrl)
    {
        if (m_MiningGroup.DetailActionButton == null || ctrl == null)
            return;

        var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
        var runtime = registry?.GetOrCreate(ctrl.NpcId);
        if (runtime == null)
            return;

        bool isMining = runtime.IsMining;
        bool isAuto = m_MiningGroup.Phase1_MiningSite != null && m_MiningGroup.Phase1_MiningSite.AutomaticMining;

        m_MiningGroup.DetailActionButton.interactable = !isMining;

        if (m_MiningGroup.DetailActionLabelTMP != null)
        {
            TextDataSO label = !isMining
                ? m_MiningGroup.DetailStartLabelText
                : (isAuto && m_MiningGroup.DetailAutoMiningLabelText != null
                    ? m_MiningGroup.DetailAutoMiningLabelText
                    : m_MiningGroup.DetailMiningLabelText);
            if (label != null)
                m_MiningGroup.DetailActionLabelTMP.text = label.GetText(m_CurrentLanguage);
        }

        m_MiningGroup.DetailActionButton.onClick.RemoveAllListeners();
        m_MiningGroup.DetailActionButton.onClick.AddListener(() =>
        {
            if (m_SelectedMineStatus != null)
                m_SelectedMineStatus.StartMining();
        });
    }

    /// <summary>
    /// DetailGroup の B-2（推定稼働限界）だけを更新する。Update() から毎フレーム呼ぶ。
    /// </summary>
    private void UpdateDetailLifespan(MineStatusCtrl ctrl)
    {
        if (m_MiningGroup.DetailLifespanTMP == null || ctrl == null) return;

        var registry = SpaceCasino.NPC.NpcDataRegistry.Instance;
        var runtime = registry?.GetOrCreate(ctrl.NpcId);
        if (runtime == null) return;

        // 現在採掘中なら経過分を加算して残存限界を計算する
        long workedSec = runtime.TotalWorkedSec;
        if (runtime.IsMining)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            workedSec += now - runtime.MiningStartTimestampUtc;
        }

        long remainSec = runtime.LifespanSec > 0L
            ? System.Math.Max(0L, runtime.LifespanSec - workedSec)
            : 0L;

        long h = remainSec / 3600L;
        long m = (remainSec % 3600L) / 60L;
        long s = remainSec % 60L;

        string lifespanLabel = m_MiningGroup.LifespanLabelText != null
            ? m_MiningGroup.LifespanLabelText.GetText(m_CurrentLanguage)
            : "推定稼働限界";
        m_MiningGroup.DetailLifespanTMP.text = $"{lifespanLabel}\n{h:00}:{m:00}:{s:00}";
    }

    void ApplyMineStatusText()
    {
        if (m_NotDisplayStartMenu) return;
        if (m_MiningGroup.Phase1_MiningSite == null) return;

        if (m_MiningGroup.BuySpeedUpTMP != null)
            m_MiningGroup.BuySpeedUpTMP.text = $"Lv {m_MiningGroup.Phase1_MiningSite.SpeedLevel}";

        var buyAutomaticTextData = m_MiningGroup.Phase1_MiningSite.AutomaticMining
            ? m_MiningGroup.BuyAutomaticAcquiredText
            : m_MiningGroup.BuyAutomaticText;
        if (buyAutomaticTextData != null)
        {
            m_MiningGroup.BuyAutomaticTMP.text = buyAutomaticTextData.GetText(m_CurrentLanguage);
            var buyAutomaticFont = m_FontSettings?.GetFont(m_CurrentLanguage);
            if (buyAutomaticFont != null) m_MiningGroup.BuyAutomaticTMP.font = buyAutomaticFont;
        }
    }

    void CancelAllDialogues()
    {
        m_BuildDialogueCts?.Cancel();
        m_MiningDialogueCts?.Cancel();
        m_ShopDialogueCts?.Cancel();

        KillTweenTarget(m_BuildGroup.BuildDialogueParent);
        KillTweenTarget(m_MiningGroup.MiningDialogueParent);
        KillTweenTarget(m_ShopGroup.ShopDialogueParent);
    }

    void KillSceneScopedUiTweens()
    {
        CancelAllDialogues();

        KillTweenTarget(m_ContextMenuCanvasGroup);
        KillTween(ref m_ContextMenuSequence);
        KillTweenTarget(m_HomeSceneParentCanvasGroup);
        KillTweenTarget(m_ChipsHeldTMP);
        KillTweenTarget(m_BuildGroup.BackIconParent);
        KillTweenTarget(m_BuildGroup.BuildModeParent);
        KillTweenTarget(m_BuildGroup.BuildDialogueParent);
        KillTweenTarget(m_MiningGroup.MiningDialogueParent);
        KillTweenTarget(m_ShopGroup.ShopDialogueParent);

        foreach (RectTransform rect in GetComponentsInChildren<RectTransform>(true))
            KillTweenTarget(rect);

        foreach (CanvasGroup group in GetComponentsInChildren<CanvasGroup>(true))
            KillTweenTarget(group);

        if (m_HoldItemRects != null)
        {
            foreach (RectTransform rect in m_HoldItemRects)
                KillTweenTarget(rect);
        }

        if (m_HoldItemGroups != null)
        {
            foreach (CanvasGroup group in m_HoldItemGroups)
                KillTweenTarget(group);
        }

        PrepareMineStatusRowsForDestroy();
    }

    void PrepareMineStatusRowsForDestroy()
    {
        foreach (MineStatusCtrl ctrl in m_MineStatusList)
            if (ctrl != null)
                ctrl.PrepareForDestroy();
    }

    public void BuyMiningSpeedUp()
    {
        if (m_MiningGroup.Phase1_MiningSite.SpeedLevel >= m_MiningGroup.Phase1_MiningSite.SpeedMaxLevel)
            return;
        if (m_PlayerData.StarChip >= m_MiningGroup.Phase1_MiningSite.SpeedUpPrice)
        {
            m_PlayerData.StarChip = 
                Mathf.Clamp(m_PlayerData.StarChip - m_MiningGroup.Phase1_MiningSite.SpeedUpPrice,
                0, int.MaxValue);
            ApplyChipsHeldUI();
            m_MiningGroup.Phase1_MiningSite.SpeedLevel++;
            ApplyMineStatusText();
            SaveManager.Instance?.SaveImmediateAsync().Forget();
        }
    }

    /// <summary>
    /// 旧「自動採掘を購入」ボタンのハンドラ。自動採掘は購入不要で常時有効になったので何もしない。
    /// ⚠️ HomeScene の AutomaticMining 行（非アクティブ化済み）の OnClick がこの名前を参照しているため、
    ///    メソッド自体は消さないこと。消すと参照が壊れた永続呼び出しがシーンに残る。
    /// </summary>
    public void BuyAutomaticMining()
    {
    }

    public void EnterShopDialogue_Event()
    {
        EnterShopDIalogue().Forget();
    }

    public UniTaskVoid EnterShopDIalogue() => OpenShopDialogueAsync(-1);

    async UniTaskVoid OpenShopDialogueAsync(int rabbitShopId)
    {
        if (StartScene.IsAnimation) return;
        // オブジェクト移動中は開かない
        if (onBuildMode) return;
        if (m_ShopPurchaseSubmitting || m_RabbitPurchasePending) return;
        if (!CanUseServiceDialogue(false, m_IsGameMenuVisible)) return;

        // 店を切り替える前に、以前の商品と購入確認を片付ける。
        if (m_IsShowShopDialogue && m_RabbitShopId != rabbitShopId)
            CloseShopDialogue(false);

        if (!PrepareServiceDialogue(false)) return;
        m_RabbitShopId = rabbitShopId;

        if (m_IsShowShopDialogue)
        {
            m_ShopSideLayout?.SetShopRefreshFoldChangedHandler(UpdateNextRefreshTimeDisplay);
            OnGameplayMenuUiOpened(m_ShopGroup.ShopDialogueRoot);
            return;
        }

        m_ShopDialogueCts?.Cancel();
        m_ShopDialogueCts?.Dispose();
        m_ShopDialogueCts = new CancellationTokenSource();

        if (m_ShopGroup.ShopDialogueParent != null)
        {
            m_ShopGroup.ShopDialogueParent.anchoredPosition = ServicePosition(false, false);
        }

        // 閉じアニメ完了時に無効化したRectMask2Dを再有効化する
        SetDialogueRectMasksEnabled(m_ShopGroup.ShopDialogueParent, true);

        try
        {
            // ホバー待機はタブが担当する。ラジアルとメニューからは即時に開く。
            await UniTask.CompletedTask;

            m_ShopGroup.ShopDialogueParent.DOKill();
            _ = m_ShopGroup.ShopDialogueParent
                .DOAnchorPos(ServicePosition(false, true), m_ShopGroup.ShopDialogueOpenDelay)
                .SetEase(Ease.OutQuad).SetLink(m_ShopGroup.ShopDialogueParent.gameObject);

            SE_InGameDialogueEnter();
            m_IsShowShopDialogue = true;
            m_ShopSideLayout?.SetShopRefreshFoldChangedHandler(UpdateNextRefreshTimeDisplay);
            ShowOasCataloguePage(true, false);
            RefreshMockBHudPresentation();
            UpdateServiceTutorialSuppression();
            InitializeShopPurchaseDestination();
            ApplyShopStateToUI();
            StartShopRefreshDisplay();
            InvalidateNavigationTargetCache();
            UpdateShopPurchaseShortcutPresentation();
            OnGameplayMenuUiOpened(m_ShopGroup.ShopDialogueRoot);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (m_ShopDialogueCts != null && !m_ShopDialogueCts.IsCancellationRequested)
            {
                m_ShopDialogueCts.Dispose();
                m_ShopDialogueCts = null;
            }
        }
    }

    public void HideShopDialogue()
    {
        if (!m_IsShowShopDialogue) return;
        if (Time.frameCount == m_ServiceOpenedFrame) return;

        if (WasCancelPressedThisFrame())
        {
            CloseShopDialogue();
            TryRestoreHomeCameraAfterSlideUiEscAsync().Forget();
            return;
        }

        if (WasPointerInteractPressedThisFrame())
        {
            if (WasPointerPressedOutsideDialogue(m_ShopGroup.ShopDialogueParent))
                CloseShopDialogue();
            return;
        }

        if (WasPointerInteractPressedThisFrame())
        {
            Vector2 mousePosition = ReadUiScreenPosition();

            // EventSystemを使ってUI要素のヒットテストを行う
            UnityEngine.EventSystems.PointerEventData pointerData = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
            {
                position = mousePosition
            };

            var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);

            bool clickedOnDialogue = false;
            foreach (var result in results)
            {
                // ShopDialogueParentまたはその子要素がヒットしたかチェック
                if (result.gameObject.transform.IsChildOf(m_ShopGroup.ShopDialogueParent) ||
                    result.gameObject.transform == m_ShopGroup.ShopDialogueParent)
                {
                    clickedOnDialogue = true;
                    break;
                }
            }

            if (!clickedOnDialogue)
            {
                // 隠しアニメーション
                m_ShopGroup.ProductDetailsParent.gameObject.SetActive(false);
                InvalidateNavigationTargetCache();
                m_ShopGroup.ShopDialogueParent
                    .DOAnchorPos(m_ShopGroup.ShopDialogueStartPosition, m_ShopGroup.ShopDialogueOpenDelay)
                    .SetEase(Ease.OutQuad);
                m_IsShowShopDialogue = false;
                InvalidateNavigationTargetCache();
            }
        }
    }

    public void GetTargetBOD(ShopIconCtrl iconCtrl)
    {
        m_ShopGroup.TargetShopIconCtrl = iconCtrl;
        m_ShopGroup.TargetSlotIndex = iconCtrl != null ? iconCtrl.SlotIndex : -1;
        RememberShopHudSelection(iconCtrl);
    }

    /// <summary>警告済みのレア度。int.MinValue は「レア度色が1つも無い」ことを表す番兵。</summary>
    readonly HashSet<int> m_WarnedRarityColorKeys = new HashSet<int>();

    /// <summary>
    /// レア度に対応する色を返します。ショップ・アイテムスライダー・建築インベントリの
    /// 3箇所が同じ色を引くための唯一の入口です。
    ///
    /// ⚠️ 範囲外のレア度でも例外を投げません。ここは建築インベントリの再構築から毎回呼ばれるので、
    /// データ入力の誤り1件で20マスの再構築ごと落ちると、インベントリが半端な状態で固まります。
    /// </summary>
    public Color GetShopIconCenterColor(int Rarity)
    {
        Color[] colors = m_ShopGroup.Rarity_Color;
        if (colors == null || colors.Length == 0)
        {
            WarnMissingRarityColorOnce(int.MinValue, "[UIcanvasCtrl] レア度色が1つも設定されていないため白で代替します。");
            return Color.white;
        }

        int index = Mathf.Clamp(Rarity - 1, 0, colors.Length - 1);
        if (index != Rarity - 1)
            WarnMissingRarityColorOnce(Rarity, $"[UIcanvasCtrl] レア度 {Rarity} に対応する色がありません。レア度 {index + 1} の色で代替します。");

        return colors[index];
    }

    /// <summary>
    /// レア度色が引けなかったことを、同じ原因につき1回だけ警告します。
    /// この関数は建築インベントリの再構築から1マスにつき1回呼ばれるので、
    /// 抑制しないと一度のページ送りで同じ警告が20件並び、他のログが流れます。
    /// </summary>
    void WarnMissingRarityColorOnce(int key, string message)
    {
        if (!m_WarnedRarityColorKeys.Add(key)) return;

        Debug.LogWarning(message);
    }

    public void SelectShopItem()
    {
        ApplySelectedShopItem(true);
    }

    void ApplySelectedShopItem(bool playSound)
    {
        if (m_ShopGroup.TargetShopIconCtrl == null)
            return;

        var bod = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        if (bod == null)
            return;

        if (playSound)
            AudioManager.Instance.PlaySE(SeType.ButtonClick);
        m_ShopGroup.ProductsName.text = bod.BuildObjNameText != null
            ? bod.BuildObjNameText.GetText(m_CurrentLanguage) : string.Empty;
        var font = m_FontSettings?.GetFont(m_CurrentLanguage);
        if (font != null)
        {
            m_ShopGroup.ProductsName.font = font;
            m_ShopGroup.ProductsDescription.font = font;
        }

        m_ShopGroup.ProductDetailsParent.gameObject.SetActive(true);
        LayoutRebuilder.ForceRebuildLayoutImmediate(m_ShopGroup.ProductDetailsParent);
        string rawDescription = bod.BuildObjDescriptionText != null
            ? bod.BuildObjDescriptionText.GetText(m_CurrentLanguage) : string.Empty;
        float availableWidth = m_ShopGroup.ProductsDescription.rectTransform.rect.width
            - m_ShopGroup.ProductsDescription.margin.x - m_ShopGroup.ProductsDescription.margin.z;
        m_ShopGroup.ProductsDescription.text = NpcDialogueLineBreaker.BalanceTwoLines(
            rawDescription,
            availableWidth,
            value => m_ShopGroup.ProductsDescription.GetPreferredValues(value, Mathf.Infinity, Mathf.Infinity).x);

        ShopSlotState slot = GetSelectedShopSlot(m_ShopGroup.TargetSlotIndex, bod);
        m_ShopSelectedQuantity = 1;
        UpdateShopQuantityUI(bod, slot);
        UpdateShopHudDetailRarity(bod);

        ApplyShopSelectionToRows();
        InvalidateNavigationTargetCache();

        // 表示時・内容変更時にスクロールを一番上に戻す
        if (m_ShopGroup.ProductsDescriptionScroll != null)
            m_ShopGroup.ProductsDescriptionScroll.verticalNormalizedPosition = 1f;
    }

    public void InitShopQuantitySelector()
    {
        if (m_ShopGroup.DecreaseQuantityButton != null)
        {
            m_ShopGroup.DecreaseQuantityButton.onClick.RemoveAllListeners();
            m_ShopGroup.DecreaseQuantityButton.onClick.AddListener(DecreaseShopQuantity_Event);
        }

        if (m_ShopGroup.IncreaseQuantityButton != null)
        {
            m_ShopGroup.IncreaseQuantityButton.onClick.RemoveAllListeners();
            m_ShopGroup.IncreaseQuantityButton.onClick.AddListener(IncreaseShopQuantity_Event);
        }

        if (m_ShopDestinationRoot != null &&
            m_ShopDestinationRoot.TryGetComponent<ToggleGroup>(out var destinationToggleGroup))
        {
            destinationToggleGroup.allowSwitchOff = false;
            if (m_ShopUseHereToggle != null)
                m_ShopUseHereToggle.group = destinationToggleGroup;
            if (m_ShopCarryHomeToggle != null)
                m_ShopCarryHomeToggle.group = destinationToggleGroup;
        }

        if (m_ShopUseHereToggle != null)
        {
            m_ShopUseHereToggle.onValueChanged.RemoveListener(OnShopUseHereToggleChanged);
            m_ShopUseHereToggle.onValueChanged.AddListener(OnShopUseHereToggleChanged);
        }

        if (m_ShopCarryHomeToggle != null)
        {
            m_ShopCarryHomeToggle.onValueChanged.RemoveListener(OnShopCarryHomeToggleChanged);
            m_ShopCarryHomeToggle.onValueChanged.AddListener(OnShopCarryHomeToggleChanged);
        }

        if (m_ShopDestinationRoot != null)
            m_ShopDestinationRoot.SetActive(false);
    }

    void InitializeShopPurchaseDestination()
    {
        bool isGuest = SpaceCasino.Network.MultiplayerSession.IsGuest;
        if (m_ShopDestinationRoot != null)
            m_ShopDestinationRoot.SetActive(isGuest);

        m_ShopCarryHomeSelected = IsRabbitShop && isGuest;
        if (!isGuest) return;

        m_ShopUseHereToggle?.SetIsOnWithoutNotify(!m_ShopCarryHomeSelected);
        m_ShopCarryHomeToggle?.SetIsOnWithoutNotify(m_ShopCarryHomeSelected);
        UpdateShopCarryHomeRemainingText();
    }

    void OnShopUseHereToggleChanged(bool isOn)
    {
        if (!isOn) return;

        m_ShopCarryHomeSelected = false;
        m_ShopCarryHomeToggle?.SetIsOnWithoutNotify(false);
        RefreshCurrentShopQuantityUI();
    }

    void OnShopCarryHomeToggleChanged(bool isOn)
    {
        if (!isOn) return;

        m_ShopCarryHomeSelected = true;
        m_ShopUseHereToggle?.SetIsOnWithoutNotify(false);
        RefreshCurrentShopQuantityUI();
    }

    void UpdateShopCarryHomeRemainingText()
    {
        int remaining = SaveManager.Instance != null
            ? SaveManager.Instance.GetGuestCarryHomeRemaining()
            : 0;
        if (m_ShopCarryHomeRemainingText != null)
        {
            m_ShopCarryHomeRemainingText.text = IsRabbitShop
                ? RabbitText("purchase_own") + "\n" + string.Format(RabbitText("carry_remaining"), remaining, SaveManager.GUEST_CARRY_HOME_SLOTS)
                : $"持ち帰る（残り {remaining}/{SaveManager.GUEST_CARRY_HOME_SLOTS}）";
            var font = m_FontSettings?.GetFont(m_CurrentLanguage);
            if (IsRabbitShop && font != null) m_ShopCarryHomeRemainingText.font = font;
        }
        if (m_ShopUseHereToggle != null)
        {
            var label = m_ShopUseHereToggle.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
            {
                label.text = IsRabbitShop ? RabbitText("purchase_host") : "ここで使う";
                var font = m_FontSettings?.GetFont(m_CurrentLanguage);
                if (IsRabbitShop && font != null) label.font = font;
            }
        }
    }

    void RefreshCurrentShopQuantityUI()
    {
        if (m_ShopGroup.TargetShopIconCtrl == null) return;

        BuildObjectData bod = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        if (bod == null) return;

        ShopSlotState slot = GetSelectedShopSlot(m_ShopGroup.TargetSlotIndex, bod);
        UpdateShopQuantityUI(bod, slot);
    }

    void UpdateShopQuantityUI(BuildObjectData bod, ShopSlotState slot)
    {
        int maxQuantity = GetShopPurchasableMax(slot);
        m_ShopSelectedQuantity = maxQuantity > 0
            ? Mathf.Clamp(m_ShopSelectedQuantity, 1, maxQuantity)
            : 1;

        if (m_ShopGroup.QuantityText != null)
            m_ShopGroup.QuantityText.text = m_ShopSelectedQuantity.ToString();

        if (m_ShopGroup.ProductsPrice != null)
            m_ShopGroup.ProductsPrice.text = (bod.Price * m_ShopSelectedQuantity).ToString();

        if (m_ShopGroup.StockInfoText != null)
        {
            string stockFormat = GetLocalizedCasinoText(m_CasinoTextTable?.ShopStockInfoFormat, "残り {0} / {1}");
            m_ShopGroup.StockInfoText.text = IsRabbitShop ? NativeText(CurrentNativeWorld, slot.IsSoldOut ? "quest_locked" : "unlimited_stock") :
                string.Format(stockFormat, slot.RemainingStock, slot.MaxStock);
        }

        if (m_ShopGroup.DecreaseQuantityButton != null)
            m_ShopGroup.DecreaseQuantityButton.interactable = maxQuantity > 0 && m_ShopSelectedQuantity > 1;
        if (m_ShopGroup.IncreaseQuantityButton != null)
            m_ShopGroup.IncreaseQuantityButton.interactable = maxQuantity > 0 && m_ShopSelectedQuantity < maxQuantity;
        if (m_ShopGroup.PurchaseButton != null)
            m_ShopGroup.PurchaseButton.interactable = maxQuantity > 0;

        UpdateShopHudPurchaseStatus(bod, slot, maxQuantity);

        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
            UpdateShopCarryHomeRemainingText();
    }

    public void IncreaseShopQuantity_Event()
    {
        if (m_ShopGroup.TargetShopIconCtrl == null)
            return;

        ShopSlotState slot = GetSelectedShopSlot(m_ShopGroup.TargetSlotIndex);
        m_ShopSelectedQuantity = Mathf.Clamp(m_ShopSelectedQuantity + 1, 1, Mathf.Max(1, GetShopPurchasableMax(slot)));
        BuildObjectData bod = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        if (bod != null)
            UpdateShopQuantityUI(bod, slot);
    }

    public void DecreaseShopQuantity_Event()
    {
        if (m_ShopGroup.TargetShopIconCtrl == null)
            return;

        ShopSlotState slot = GetSelectedShopSlot(m_ShopGroup.TargetSlotIndex);
        m_ShopSelectedQuantity = Mathf.Clamp(m_ShopSelectedQuantity - 1, 1, Mathf.Max(1, GetShopPurchasableMax(slot)));
        BuildObjectData bod = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        if (bod != null)
            UpdateShopQuantityUI(bod, slot);
    }

    public void SelectBuyButton()
    {
        RequestShopPurchaseConfirmation();
    }

    async UniTask SelectBuyButtonAsync()
    {
        if (IsRabbitShop) { await PurchaseRabbitProductAsync(); return; }
        if (m_ShopGroup.TargetShopIconCtrl == null)
            return;

        BuildObjectData bod = m_ShopGroup.TargetShopIconCtrl.ReturnBOD();
        if (bod == null)
            return;

        ShopSlotState slot = ShopManager.Instance != null
            ? ShopManager.Instance.GetSlot(m_ShopGroup.TargetSlotIndex)
            : new ShopSlotState(bod, 1, 1);

        if (SpaceCasino.Network.MultiplayerSession.IsGuest && m_ShopCarryHomeSelected &&
            (SaveManager.Instance == null || SaveManager.Instance.GetGuestCarryHomeRemaining() <= 0))
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log("持ち帰り枠に空きがないため購入できません");
            return;
        }

        // インベントリ上限（DEFAULT_INVENTORY_SIZE）と在庫の両方を考慮した購入可能数量
        int purchasableMax = GetShopPurchasableMax(slot);
        if (purchasableMax <= 0)
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log("インベントリがいっぱい、または在庫がないため購入できません");
            return;
        }

        int quantity = Mathf.Clamp(m_ShopSelectedQuantity, 1, purchasableMax);
        int totalCost = bod.Price * quantity;

        // ⚠️ 購入先はここで確定させること。ホストの応答を待つ間もトグルは操作でき、
        //    後で m_ShopCarryHomeSelected を読み直すと、上限を計算したときと違う枠へ配ってしまう。
        //    持ち帰りのつもりで買った物がホスト惑星専用枠へ入り、応答待ちの設置を戻すために
        //    空けてある枠まで埋めるため、拒否が返ったときにプレイヤーの持ち物が1個消える。
        bool carryHomeSelected =
            SpaceCasino.Network.MultiplayerSession.IsGuest && m_ShopCarryHomeSelected;

        int tutorialSupport = quantity == 1
            ? SpaceCasino.UI.TutorialFlow.PurchaseSupport(bod, totalCost, m_PlayerData.StarChip) : 0;
        if ((long)m_PlayerData.StarChip + tutorialSupport < totalCost || slot.IsSoldOut)
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log("所持チップが足りないか在庫がありません");
            return;
        }

        bool purchased;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            // ゲストは在庫共有・ホスト権威のため、ホストの検証結果を待つ
            ShopNetworkSync shopSync = FindAnyObjectByType<ShopNetworkSync>();
            purchased = shopSync != null &&
                        await shopSync.RequestPurchaseAsync(m_ShopGroup.TargetSlotIndex, quantity);
        }
        else
        {
            purchased = ShopManager.Instance == null ||
                        ShopManager.Instance.TryPurchase(m_ShopGroup.TargetSlotIndex, quantity);
        }

        if (!purchased)
        {
            AudioManager.Instance.PlaySE(SeType.GetFailure);
            Debug.Log("購入処理に失敗しました（在庫不足／他プレイヤーが購入済み）");
            return;
        }

        AudioManager.Instance.PlaySE(SeType.ShopPurchaseConfirm);
        m_PlayerData.StarChip = Mathf.Clamp(m_PlayerData.StarChip - totalCost + tutorialSupport, 0, int.MaxValue);
        SpaceCasino.UI.TutorialFlow.Purchased(tutorialSupport);
        ApplyChipsHeldUI();

        // チュートリアルの「ショップで買う」判定。購入が成立したここで通知する
        SpaceCasino.UI.TutorialQuestCtrl.Notify(SpaceCasino.UI.TutorialQuestId.BuyBuildObject);

        for (int q = 0; q < quantity; q++)
        {
            if (carryHomeSelected)
            {
                // 持ち帰り枠へ（スロット上限。溢れたら以降は打ち切り）
                if (!SaveManager.Instance.TryAddGuestCarryHome(bod))
                    break;
            }
            else
            {
                // ホスト惑星専用枠（＝アクティブ枠 BOInventory）へ。ソロ・ホストもここを通る
                AddShopItemToInventory(bod);
            }
        }

        ShopSlotState updatedSlot = ShopManager.Instance != null
            ? ShopManager.Instance.GetSlot(m_ShopGroup.TargetSlotIndex)
            : ShopSlotState.Empty;

        if (updatedSlot.IsSoldOut)
            m_ShopGroup.TargetShopIconCtrl.FilterIconImage();

        m_ShopSelectedQuantity = 1;
        UpdateShopQuantityUI(bod, updatedSlot);
        m_ShopGroup.TargetShopIconCtrl.SetStock(updatedSlot.RemainingStock, updatedSlot.MaxStock);

        RefreshInventory();
        OnInventoryChanged?.Invoke();
        // ゲストのフルセーブはホスト惑星の配置物等でセーブを汚染するため走らせない。
        // 購入分（チップ・インベントリ）は退出時に SaveGuestChips* が持ち帰り書き戻しする。
        if (!SpaceCasino.Network.MultiplayerSession.IsGuest)
            SaveManager.Instance?.SaveImmediateAsync().Forget();
    }

    /// <summary>
    /// ショップで購入可能な最大数量。在庫数とインベントリ空きスロット数の小さい方を返す。
    /// </summary>
    int GetShopPurchasableMax(ShopSlotState slot)
    {
        int byStock = Mathf.Max(0, slot.RemainingStock);
        bool carryHome = SpaceCasino.Network.MultiplayerSession.IsGuest && m_ShopCarryHomeSelected;
        if (carryHome)
            return Mathf.Min(byStock, SaveManager.Instance != null ? SaveManager.Instance.GetGuestCarryHomeCapacity() : 0);

        // ⚠️ 応答待ちの設置要求がある間は、その件数ぶんの空きを買えないようにすること。
        //    設置は要求を送る前に手持ちを1個減らしており、ホストに拒否されたらそこへ戻す。
        //    ここで最後の空きまで買われると戻す先が無くなり、プレイヤーが確かに持っていた
        //    物が消える（回収の TryReserveInventorySlot も同じ理由で同じ件数を残している）。
        // ⚠️ 引くのは購入品が BOInventory へ入るときだけ。持ち帰りを選んでいるときの購入は
        //    TryAddGuestCarryHome が受けるので BOInventory には触れない。ここで引くと、
        //    持ち帰り枠に空きがあるのに買えなくなる。
        int reservedForPendingPlace = carryHome ? 0 : m_PendingPlaceRestoreCount;
        int byInventory = BOInventory != null
            ? Mathf.Max(0, BOInventory.FreeSlotCount - reservedForPendingPlace)
            : byStock;
        int result = Mathf.Min(byStock, byInventory);

        return result;
    }

    void AddShopItemToInventory(BuildObjectData bod)
    {
        if (BOInventory == null)
            return;

        // 上限（DEFAULT_INVENTORY_SIZE）を尊重して追加する
        BOInventory.TryAdd(bod);
    }

    void ApplyShopStateToUI()
    {
        if (IsRabbitShop) { ApplyRabbitShopStateToUI(); return; }
        if (ShopManager.Instance == null || m_ShopGroup.ShopDialogueParent == null)
            return;

        if (m_ShopSideLayout == null)
        {
            Debug.LogError("[OAS HUD] Shopの商品行Layout参照がありません。", this);
            return;
        }

        IReadOnlyList<ShopIconCtrl> icons = m_ShopSideLayout.EnsureRuntimeShopRows(ShopManager.Instance.SlotCount);
        int visibleRowCount = Mathf.Min(ShopManager.Instance.SlotCount, icons.Count);
        for (int i = 0; i < visibleRowCount; i++)
        {
            ShopSlotState slot = ShopManager.Instance.GetSlot(i);
            icons[i].SetSlotIndex(i);
            icons[i].SetBOD(slot.Data);
            icons[i].ApplyInventoryHudTheme(m_OasHudThemeRuntime, m_FontSettings?.GetFont(m_CurrentLanguage));
            icons[i].SetStock(slot.RemainingStock, slot.MaxStock);

            if (slot.IsSoldOut)
                icons[i].FilterIconImage();
            else
                icons[i].ResetSoldState();
        }

        UpdateNextRefreshTimeDisplay();
        RefreshShopChipsHeldText();
        m_ShopSideLayout?.RefreshRows();
        ApplyShopInventoryHudFilter();
    }

    /// <summary>選択中の行だけを反転表示にする（台帳方式の選択同期）。</summary>
    void ApplyShopSelectionToRows()
    {
        if (m_ShopGroup.ShopDialogueParent == null)
            return;

        IReadOnlyList<ShopIconCtrl> icons = m_ShopSideLayout != null
            ? m_ShopSideLayout.RuntimeShopRows
            : System.Array.Empty<ShopIconCtrl>();
        for (int i = 0; i < icons.Count; i++)
            icons[i].SetRowSelected(icons[i] == m_ShopGroup.TargetShopIconCtrl);
    }

    /// <summary>
    /// 右ペインを未選択状態（プレースホルダ）にする。
    /// 常設ペインのため非表示にはせず、購入操作だけを無効化する。
    /// </summary>
    void ShowShopDetailsPlaceholder()
    {
        if (m_ShopGroup.ProductDetailsParent != null)
            m_ShopGroup.ProductDetailsParent.gameObject.SetActive(true);

        if (m_ShopGroup.ProductsName != null)
            m_ShopGroup.ProductsName.text = string.Empty;
        if (m_ShopGroup.ProductsDescription != null)
            m_ShopGroup.ProductsDescription.text = GetLocalizedCasinoText(m_ShopSelectPromptText, "商品を選択してください");
        if (m_ShopGroup.ProductsPrice != null)
            m_ShopGroup.ProductsPrice.text = string.Empty;
        if (m_ShopGroup.StockInfoText != null)
            m_ShopGroup.StockInfoText.text = string.Empty;
        if (m_ShopGroup.QuantityText != null)
            m_ShopGroup.QuantityText.text = string.Empty;

        if (m_ShopGroup.PurchaseButton != null)
            m_ShopGroup.PurchaseButton.interactable = false;
        if (m_ShopGroup.DecreaseQuantityButton != null)
            m_ShopGroup.DecreaseQuantityButton.interactable = false;
        if (m_ShopGroup.IncreaseQuantityButton != null)
            m_ShopGroup.IncreaseQuantityButton.interactable = false;

        InvalidateNavigationTargetCache();
    }

    /// <summary>
    /// ショップダイアログ上部の所持チップ表示を、指定した枚数で書き換える。
    /// HUD のカウントアップ（ApplyChipsHeldUI）から途中値ごと渡されるため、
    /// ここでは Tween を持たず値の反映だけを行う。
    /// </summary>
    void ApplyShopChipsHeldText(int chips)
    {
        if (m_ShopGroup == null || m_ShopGroup.ChipsHeldTMP == null)
            return;

        string format = GetLocalizedCasinoText(m_CasinoTextTable?.ShopChipsHeldFormat, "所持チップ: {0}");
        m_ShopGroup.ChipsHeldTMP.text = string.Format(format, chips.ToString("N0"));
    }

    /// <summary>
    /// ショップの所持チップ表示を作り直す（ダイアログを開いた時・品揃え更新時・言語切替時）。
    /// HUD のカウントアップ実行中はその途中値に合わせる。最終値を書いてしまうと、
    /// 直後のフレームで Tween が途中値を書き戻し、数字が飛んで巻き戻る。
    /// </summary>
    void RefreshShopChipsHeldText()
    {
        int chips = m_PlayerData != null ? m_PlayerData.StarChip : 0;

        if (m_ChipsHeldTMP != null && DOTween.IsTweening(m_ChipsHeldTMP))
            chips = m_PreviousChipCount;

        ApplyShopChipsHeldText(chips);
    }

    void UpdateNextRefreshTimeDisplay()
    {
        if (IsRabbitShop)
        {
            string message = RabbitText("local_shop_footer");
            if (m_ShopGroup.NextRefreshTimeTMP != null) m_ShopGroup.NextRefreshTimeTMP.text = message;
            m_ShopSideLayout?.SetShopRefreshText(message);
            return;
        }
        if (m_ShopGroup.NextRefreshTimeTMP == null || ShopManager.Instance == null)
            return;

        TMP_Text label = m_ShopGroup.NextRefreshTimeTMP;
        var font = m_FontSettings?.GetFont(m_CurrentLanguage);
        if (font != null) label.font = font;
        m_OasHudThemeRuntime?.ApplyBody(label);
        bool foldedSideHud = m_ShopSideLayout != null && m_ShopSideLayout.IsSide &&
                             !m_ShopSideLayout.IsShopRefreshExpanded;
        if (SpaceCasino.Network.MultiplayerSession.IsGuest)
        {
            // ホストの時差は在庫スナップショットに含まれない。ゲストの時計で予告しない。
            label.text = foldedSideHud ? m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => "NEXT RESTOCK  HOST CLOCK",
                LocalizationLanguage.CN => "下次更新  房主时间",
                LocalizationLanguage.RU => "ОБНОВЛЕНИЕ  ПО ВРЕМЕНИ ХОСТА",
                LocalizationLanguage.KO => "다음 갱신  호스트 시간",
                _ => "次回更新  ホスト時刻基準",
            } : m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => "Stock refreshes at fixed real-world times\non the host's local clock.",
                LocalizationLanguage.CN => "商品按现实时间定时更新\n以房主的当地时间为准。",
                LocalizationLanguage.RU => "Ассортимент обновляется по реальному\nместному времени хоста.",
                LocalizationLanguage.KO => "상품은 실제 시간에 맞춰 갱신됩니다.\n호스트의 현지 시간을 따릅니다.",
                _ => "品揃えは現実の決まった時刻に更新されます\nホストの現地時刻に従います"
            };
            m_ShopSideLayout?.SetShopRefreshText(label.text);
            return;
        }
        DateTime next = ShopManager.Instance.GetNextRefreshTime();
        var remaining = TimeSpan.FromSeconds(Math.Max(0d, Math.Ceiling((next - DateTime.Now).TotalSeconds)));
        string countdown = $"{(int)remaining.TotalHours:00}:{remaining.Minutes:00}:{remaining.Seconds:00}";
        if (foldedSideHud)
        {
            label.text = m_CurrentLanguage switch
            {
                LocalizationLanguage.EN => $"NEXT {next:MM/dd HH:mm}  /  {countdown}",
                LocalizationLanguage.CN => $"下次 {next:MM/dd HH:mm}  ／  {countdown}",
                LocalizationLanguage.RU => $"СЛЕД. {next:MM/dd HH:mm}  /  {countdown}",
                LocalizationLanguage.KO => $"다음 {next:MM/dd HH:mm}  ／  {countdown}",
                _ => $"次回 {next:MM/dd HH:mm}  ／  あと {countdown}",
            };
            m_ShopSideLayout?.SetShopRefreshText(label.text);
            return;
        }
        string refreshFormat = GetLocalizedCasinoText(m_CasinoTextTable?.ShopNextRefreshTimeFormat,
            "現実の時刻で更新（PCの現地時刻）\n毎日 {2}\n次回 {0}  ／  あと {1}");
        label.text = string.Format(refreshFormat, next.ToString("MM/dd HH:mm"), countdown,
            ShopManager.Instance.GetRefreshScheduleText());
        m_ShopSideLayout?.SetShopRefreshText(label.text);
    }

    void StartShopRefreshDisplay()
    {
        StopShopRefreshDisplay();
        m_ShopRefreshDisplayCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
        RunShopRefreshDisplayAsync(m_ShopRefreshDisplayCts.Token).Forget();
    }

    void StopShopRefreshDisplay()
    {
        m_ShopRefreshDisplayCts?.Cancel();
        m_ShopRefreshDisplayCts?.Dispose();
        m_ShopRefreshDisplayCts = null;
    }

    async UniTaskVoid RunShopRefreshDisplayAsync(CancellationToken token)
    {
        try
        {
            while (m_IsShowShopDialogue)
            {
                UpdateNextRefreshTimeDisplay();
                await UniTask.Delay(1000, ignoreTimeScale: true, cancellationToken: token);
            }
        }
        catch (OperationCanceledException) { }
    }

    void OnShopRefreshed()
    {
        if (!m_IsShowShopDialogue) return;
        if (IsRabbitShop)
        {
            // 通常店の補充で現地の商品一覧を再選択せず、共通の持ち帰り枠だけ更新する。
            UpdateShopCarryHomeRemainingText();
            RefreshCurrentShopQuantityUI();
            return;
        }
        ApplyShopStateToUI();
    }

    void OnShopRefreshedDuringPlay()
    {
        ShowShopRefreshNotificationAsync().Forget();
    }

    /// <summary>
    /// 個別購入（自分・他プレイヤー問わず）で1スロットの在庫が変化したときの反映。
    /// ダイアログを開いている間だけ、該当アイコンの在庫数（フラッシュ付き）と売切表現を更新し、
    /// そのスロットが選択中なら右ペインの詳細も即時更新する。トーストは出さない（静かに数字だけ更新）。
    /// </summary>
    void OnShopSlotStockChanged(int slotIndex)
    {
        if (IsRabbitShop) return;
        if (!m_IsShowShopDialogue)
            return;
        if (m_ShopGroup.ShopDialogueParent == null || ShopManager.Instance == null)
            return;

        ShopSlotState slot = ShopManager.Instance.GetSlot(slotIndex);

        IReadOnlyList<ShopIconCtrl> icons = m_ShopSideLayout != null
            ? m_ShopSideLayout.RuntimeShopRows
            : System.Array.Empty<ShopIconCtrl>();
        foreach (ShopIconCtrl icon in icons)
        {
            if (icon == null || icon.SlotIndex != slotIndex)
                continue;

            icon.SetStock(slot.RemainingStock, slot.MaxStock, true);
            if (slot.IsSoldOut)
                icon.FilterIconImage();
            else
                icon.ResetSoldState();
            break;
        }

        // 選択中の商品が変化したら右ペインの残数・購入可能数・購入ボタンも即反映する。
        if (m_ShopGroup.TargetSlotIndex == slotIndex)
            RefreshCurrentShopQuantityUI();
        ApplyShopInventoryHudFilter();
    }

    async UniTaskVoid ShowShopRefreshNotificationAsync()
    {
        // タイトル画面表示中はショップ更新通知を出さない
        if (IsTitleScreenActive)
            return;

        if (m_ShopGroup.RefreshNotificationCG == null)
            return;

        m_RefreshNotificationCts?.Cancel();
        m_RefreshNotificationCts?.Dispose();
        m_RefreshNotificationCts = new CancellationTokenSource();
        CancellationTokenSource notificationCts = m_RefreshNotificationCts;
        CancellationToken token = notificationCts.Token;

        if (m_ShopGroup.RefreshNotificationText != null)
            m_ShopGroup.RefreshNotificationText.text = GetLocalizedCasinoText(m_CasinoTextTable?.ShopRefreshNotificationText, "ショップが更新されました");

        try
        {
            m_ShopGroup.RefreshNotificationCG.gameObject.SetActive(true);
            m_ShopGroup.RefreshNotificationCG.DOKill();
            await m_ShopGroup.RefreshNotificationCG
                .DOFade(1f, 0.3f)
                .ToUniTask(TweenCancelBehaviour.KillAndCancelAwait, cancellationToken: token);

            await UniTask.Delay(
                Mathf.RoundToInt(m_ShopGroup.RefreshNotificationDuration * 1000f),
                cancellationToken: token);

            await m_ShopGroup.RefreshNotificationCG
                .DOFade(0f, 0.5f)
                .ToUniTask(TweenCancelBehaviour.KillAndCancelAwait, cancellationToken: token);

            m_ShopGroup.RefreshNotificationCG.gameObject.SetActive(false);
        }
        catch (OperationCanceledException)
        {
            if (m_ShopGroup.RefreshNotificationCG != null)
            {
                // キャンセル処理が停止中のTweenを再度Killすると、DOTweenの管理配列が壊れる。
                // Tweenの停止はToUniTaskに任せ、ここでは表示だけを片付ける。
                m_ShopGroup.RefreshNotificationCG.alpha = 0f;
                m_ShopGroup.RefreshNotificationCG.gameObject.SetActive(false);
            }
        }
        finally
        {
            if (ReferenceEquals(m_RefreshNotificationCts, notificationCts))
            {
                notificationCts.Dispose();
                m_RefreshNotificationCts = null;
            }
        }
    }

    void OnNpcSpawnedDuringPlay(NpcDataSO npcData, int spawnCount)
    {
        ShowNpcSpawnNotificationAsync().Forget();
    }

    /// <summary>
    /// NPC出現通知を表示する（ショップ更新通知と同じフェードイン→保持→フェードアウト形式）
    /// </summary>
    async UniTaskVoid ShowNpcSpawnNotificationAsync()
    {
        // タイトル画面表示中はNPC出現通知を出さない
        if (IsTitleScreenActive)
            return;

        if (Fixed == null || Fixed.NpcSpawnNotificationCG == null)
            return;

        // 表示中は再スタートしない（メッセージは共通のため多重表示は不要。
        // 同一フレームで複数NPCがスポーンした際の Cancel → Kill 連打による
        // DOTween 内部リスト破損（IndexOutOfRangeException）も防ぐ）
        if (m_NpcSpawnNotificationCts != null)
            return;

        m_NpcSpawnNotificationCts = new CancellationTokenSource();
        CancellationTokenSource notificationCts = m_NpcSpawnNotificationCts;
        CancellationToken token = notificationCts.Token;

        if (Fixed.NpcSpawnNotificationText != null)
            Fixed.NpcSpawnNotificationText.text = GetLocalizedCasinoText(m_CasinoTextTable?.NpcSpawnNotificationText, "新しい訪問者が惑星にやってきました");

        try
        {
            Fixed.NpcSpawnNotificationCG.gameObject.SetActive(true);
            Fixed.NpcSpawnNotificationCG.DOKill();
            await Fixed.NpcSpawnNotificationCG
                .DOFade(1f, 0.3f)
                .ToUniTask(cancellationToken: token);

            await UniTask.Delay(
                Mathf.RoundToInt(Fixed.NpcSpawnNotificationDuration * 1000f),
                cancellationToken: token);

            await Fixed.NpcSpawnNotificationCG
                .DOFade(0f, 0.5f)
                .ToUniTask(cancellationToken: token);

            Fixed.NpcSpawnNotificationCG.gameObject.SetActive(false);
        }
        catch (OperationCanceledException)
        {
            if (Fixed.NpcSpawnNotificationCG != null)
            {
                Fixed.NpcSpawnNotificationCG.DOKill();
                Fixed.NpcSpawnNotificationCG.alpha = 0f;
                Fixed.NpcSpawnNotificationCG.gameObject.SetActive(false);
            }
        }
        finally
        {
            if (ReferenceEquals(m_NpcSpawnNotificationCts, notificationCts))
            {
                notificationCts.Dispose();
                m_NpcSpawnNotificationCts = null;
            }
        }
    }

    /// <summary>
    /// 緑化段階の呼称を返す。テキストテーブルに多言語の呼称があればそれを使い、
    /// 無ければ呼び出し元が渡してきた文字列（HomePlanetGrowthRewardSO の日本語）へ落とす。
    /// 段階数はプロファイル側の設定で増減しうるので、配列の範囲外は素通しする。
    /// </summary>
    string ResolveGrowthStageName(int stageIndex, string fallback)
    {
        TextDataSO[] names = m_CasinoTextTable?.GrowthStageNameTexts;
        if (names != null && stageIndex >= 0 && stageIndex < names.Length && names[stageIndex] != null)
        {
            string localized = names[stageIndex].GetText(m_CurrentLanguage);
            if (!string.IsNullOrEmpty(localized)) return localized;
        }

        return fallback ?? string.Empty;
    }

    /// <summary>
    /// ホーム惑星の緑化段階アップのテロップを表示する。
    /// パネルがせり上がったあと、見出し → 段階名 → 報酬カードの順に登場させる。
    /// UI が未割当のときは何も出さず、同じ秒数だけ待って返る（カットシーンの尺を変えないため）。
    /// </summary>
    public async UniTask ShowGrowthTelopAsync(
        int stageIndex,
        string stageName,
        IReadOnlyList<SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetGrowthRewardGranter.RewardLine> rewardLines,
        float holdSeconds,
        CancellationToken cancellationToken)
    {
        if (Fixed == null || Fixed.GrowthTelopCG == null)
        {
            await UniTask.Delay(
                TimeSpan.FromSeconds(holdSeconds), DelayType.UnscaledDeltaTime,
                cancellationToken: cancellationToken);
            return;
        }

        string headingFormat = GetLocalizedCasinoText(
            m_CasinoTextTable?.GrowthTelopHeadingText, "緑化段階 {0}");

        if (Fixed.GrowthTelopHeadingText != null)
        {
            Fixed.GrowthTelopHeadingText.text = string.Format(headingFormat, stageIndex);
            ApplyLocalizedFont(Fixed.GrowthTelopHeadingText);
        }
        if (Fixed.GrowthTelopStageNameText != null)
        {
            // 呼び出し元が渡してくるのは HomePlanetGrowthRewardSO の日本語。
            // テキストテーブルに多言語の呼称があればそちらを優先する。
            string stageLine = ResolveGrowthStageName(stageIndex, stageName);

            // 体験版・プレイテスト版は上限段階で緑化が止まる。到達した段階の名前の下に、
            // 一段小さく「続きは製品版」を添える。上限に達したあとは段階アップ自体が
            // 起きないので、この文面が出る機会は多くても1回きり
            // （カットシーンを Space / A でスキップすると 0 回になる）。
            //
            // ⚠️ このTMPは折り返し無効（m_TextWrappingMode: 0）・はみ出し可視（Overflow）で、
            //    枠は 864×140px。2行にすると自動サイズは枠の高さで頭打ちになり（Play Mode 実測で
            //    86pt → 62pt）、その大きさのまま横へ伸びて枠の外へ流れ出す。
            //    Play Mode 実測の目安で「ラテン/キリル45字・ハングル20字・CJK20字」に収めること
            //    （最初に書いた RU の81字は枠幅864pxに対して実測99.7%まで迫った）。
            if (DemoBuild.IsGrowthStageCapped(stageIndex))
            {
                string capNotice = GetLocalizedCasinoText(
                    m_CasinoTextTable?.DemoGrowthCapNoticeLabel,
                    "体験版の緑化はここまで。続きは製品版で");
                stageLine = string.IsNullOrEmpty(stageLine)
                    ? capNotice
                    : $"{stageLine}\n<size=55%>{capNotice}</size>";
            }

            Fixed.GrowthTelopStageNameText.text = stageLine;
            ApplyLocalizedFont(Fixed.GrowthTelopStageNameText);
        }

        var generatedCards = new List<GameObject>();
        var cardRects = new List<RectTransform>();
        bool rewardTextWasHidden = false;
        CanvasGroup group = Fixed.GrowthTelopCG;
        TextMeshProUGUI headingText = Fixed.GrowthTelopHeadingText;
        TextMeshProUGUI stageNameText = Fixed.GrowthTelopStageNameText;
        TextMeshProUGUI rewardText = Fixed.GrowthTelopRewardText;
        RectTransform groupRect = null;
        Vector2 originalAnchoredPosition = Vector2.zero;
        if (group.TryGetComponent<RectTransform>(out var growthTelopRect))
        {
            groupRect = growthTelopRect;
            originalAnchoredPosition = groupRect.anchoredPosition;
        }

        float fadeSeconds = Mathf.Max(0f, Fixed.GrowthTelopFadeSeconds);

        try
        {
            if (Fixed.GrowthTelopRewardRow != null &&
                Fixed.GrowthTelopRewardCardTemplate != null &&
                rewardLines != null && rewardLines.Count > 0)
            {
                // ⚠️ 報酬カードを作る前にパネルを立てておくこと。
                //    UGUI の LayoutRebuilder は非アクティブな階層のレイアウトを一切計算しないため、
                //    非アクティブのまま測ると下の縮小判定がテンプレートの初期幅（200px）を読んでしまい、
                //    どれだけ長い名前でも縮小が発動しない。alpha は 0 のままなので画面には出ない
                //    （下でフェードインの初期状態を作り直すまで、同じフレーム内で完結する）。
                group.DOKill();
                group.alpha = 0f;
                group.gameObject.SetActive(true);

                if (Fixed.GrowthTelopRewardText != null)
                {
                    Fixed.GrowthTelopRewardText.gameObject.SetActive(false);
                    rewardTextWasHidden = true;
                }

                for (int i = 0; i < rewardLines.Count; i++)
                {
                    RectTransform card = Instantiate(
                        Fixed.GrowthTelopRewardCardTemplate, Fixed.GrowthTelopRewardRow);
                    card.gameObject.SetActive(true);
                    card.localScale = Vector3.zero;
                    generatedCards.Add(card.gameObject);
                    cardRects.Add(card);

                    SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetGrowthRewardGranter.RewardLine line =
                        rewardLines[i];

                    Transform iconTransform = card.Find("Icon");
                    if (iconTransform != null && iconTransform.TryGetComponent<Image>(out var iconImage))
                    {
                        bool hasIcon = line.Icon != null;
                        iconImage.gameObject.SetActive(hasIcon);
                        if (hasIcon)
                        {
                            iconImage.sprite = line.Icon;
                        }
                    }

                    Transform labelTransform = card.Find("Label");
                    if (labelTransform != null &&
                        labelTransform.TryGetComponent<TextMeshProUGUI>(out var labelText))
                    {
                        labelText.text = line.Label ?? string.Empty;
                        // 報酬名は BuildObjectData 側で既に多言語化されている。
                        // カードはテンプレートの複製なのでフォントは日本語のままになる。ここで揃える。
                        ApplyLocalizedFont(labelText);
                        if (line.Icon == null)
                        {
                            labelText.color = new Color(1f, 0.706f, 0.369f, 1f);
                        }
                    }
                }
            }

            // カードの合計幅が枠を超えるときは行ごと縮小する。
            // 言語によって語長が大きく変わり（Play Mode 実測: ロシア語の段階2で 1082px / 枠 864px、
            // 日本語は 811px で収まる）、そのままだとカードが枠外へはみ出す。カード個別の
            // 拡大トゥイーンはカード自身の localScale を触るので、行のスケールとは干渉しない。
            // ⚠️ ここが正しく測れるのは、上でパネルを活性化してあるからである。
            if (cardRects.Count > 0 && Fixed.GrowthTelopRewardRow != null)
            {
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(Fixed.GrowthTelopRewardRow);

                float available = Fixed.GrowthTelopRewardRow.rect.width;
                float used = 0f;
                if (Fixed.GrowthTelopRewardRow.TryGetComponent<HorizontalLayoutGroup>(out var rowLayout))
                {
                    used += Mathf.Max(0, cardRects.Count - 1) * rowLayout.spacing;
                }
                for (int i = 0; i < cardRects.Count; i++)
                {
                    used += cardRects[i].rect.width;
                }

                float rowScale = (available > 0f && used > available) ? available / used : 1f;
                Fixed.GrowthTelopRewardRow.localScale = Vector3.one * rowScale;
            }

            if (generatedCards.Count == 0 && rewardText != null)
            {
                var labels = new List<string>();
                if (rewardLines != null)
                {
                    for (int i = 0; i < rewardLines.Count; i++)
                    {
                        labels.Add(rewardLines[i].Label ?? string.Empty);
                    }
                }

                string fallbackText = string.Join(" / ", labels);
                rewardText.text = fallbackText;
                ApplyLocalizedFont(rewardText);
                rewardText.gameObject.SetActive(!string.IsNullOrEmpty(fallbackText));
            }

            // 報酬カードを作らなかった経路ではまだ立てていない。ここで揃える
            // （カードを作った経路では既に活性化済みで、alpha も 0 のまま）。
            group.DOKill();
            group.alpha = 0f;
            if (groupRect != null)
            {
                groupRect.DOKill();
                groupRect.anchoredPosition = originalAnchoredPosition
                    - Vector2.up * Fixed.GrowthTelopSlideDistance;
            }
            if (headingText != null)
            {
                headingText.DOKill();
                headingText.alpha = 0f;
            }
            if (stageNameText != null)
            {
                stageNameText.DOKill();
                stageNameText.alpha = 0f;
                stageNameText.transform.localScale = Vector3.one * 1.25f;
            }
            group.gameObject.SetActive(true);

            Tween panelFadeTween = group.DOFade(1f, fadeSeconds).SetUpdate(true);
            if (groupRect != null)
            {
                Tween panelSlideTween = groupRect
                    .DOAnchorPos(originalAnchoredPosition, fadeSeconds)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true);
                await UniTask.WhenAll(
                    panelFadeTween.ToUniTask(cancellationToken: cancellationToken),
                    panelSlideTween.ToUniTask(cancellationToken: cancellationToken));
            }
            else
            {
                await panelFadeTween.ToUniTask(cancellationToken: cancellationToken);
            }

            await UniTask.Delay(
                TimeSpan.FromSeconds(0.15f), DelayType.UnscaledDeltaTime,
                cancellationToken: cancellationToken);
            if (headingText != null)
            {
                await headingText.DOFade(1f, 0.20f).SetUpdate(true)
                    .ToUniTask(cancellationToken: cancellationToken);
            }
            else
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(0.20f), DelayType.UnscaledDeltaTime,
                    cancellationToken: cancellationToken);
            }

            await UniTask.Delay(
                TimeSpan.FromSeconds(0.20f), DelayType.UnscaledDeltaTime,
                cancellationToken: cancellationToken);
            if (stageNameText != null)
            {
                Tween stageFadeTween = stageNameText.DOFade(1f, 0.20f).SetUpdate(true);
                Tween stageScaleTween = stageNameText.transform
                    .DOScale(Vector3.one, 0.35f)
                    .SetEase(Ease.OutBack)
                    .SetUpdate(true);
                await UniTask.WhenAll(
                    stageFadeTween.ToUniTask(cancellationToken: cancellationToken),
                    stageScaleTween.ToUniTask(cancellationToken: cancellationToken));
            }
            else
            {
                await UniTask.Delay(
                    TimeSpan.FromSeconds(0.35f), DelayType.UnscaledDeltaTime,
                    cancellationToken: cancellationToken);
            }

            await UniTask.Delay(
                TimeSpan.FromSeconds(0.25f), DelayType.UnscaledDeltaTime,
                cancellationToken: cancellationToken);
            if (cardRects.Count > 0)
            {
                float cardInterval = Mathf.Max(0f, Fixed.GrowthTelopCardInterval);
                var cardSequence = DOTween.Sequence().SetUpdate(true);
                for (int i = 0; i < cardRects.Count; i++)
                {
                    Tween cardTween = cardRects[i]
                        .DOScale(Vector3.one, 0.25f)
                        .SetEase(Ease.OutBack)
                        .SetUpdate(true);
                    cardSequence.Insert(i * cardInterval, cardTween);
                }
                await cardSequence.ToUniTask(cancellationToken: cancellationToken);
            }

            await UniTask.Delay(
                TimeSpan.FromSeconds(holdSeconds), DelayType.UnscaledDeltaTime,
                cancellationToken: cancellationToken);
            await group.DOFade(0f, fadeSeconds).SetUpdate(true)
                .ToUniTask(cancellationToken: cancellationToken);
        }
        finally
        {
            for (int i = 0; i < generatedCards.Count; i++)
            {
                if (generatedCards[i] != null)
                {
                    generatedCards[i].transform.DOKill();
                    Destroy(generatedCards[i]);
                }
            }
            generatedCards.Clear();
            cardRects.Clear();

            // はみ出し対策で縮めた行のスケールを戻す。次回の再生へ持ち越さない。
            if (Fixed != null && Fixed.GrowthTelopRewardRow != null)
            {
                Fixed.GrowthTelopRewardRow.localScale = Vector3.one;
            }

            if (group != null)
            {
                group.DOKill();
                group.alpha = 0f;
                group.gameObject.SetActive(false);
            }
            if (groupRect != null)
            {
                groupRect.DOKill();
                groupRect.anchoredPosition = originalAnchoredPosition;
            }
            if (headingText != null)
            {
                headingText.DOKill();
                headingText.transform.localScale = Vector3.one;
                headingText.alpha = 1f;
            }
            if (stageNameText != null)
            {
                stageNameText.DOKill();
                stageNameText.transform.localScale = Vector3.one;
                stageNameText.alpha = 1f;
            }
            if (rewardTextWasHidden && rewardText != null)
            {
                rewardText.gameObject.SetActive(true);
            }
        }
    }

    /// <summary>
    /// ゲームを終了する（インスペクターのボタンに割り当て可能）
    /// </summary>
    void ResolveShopPurchaseButtonReferences()
    {
        Transform root = m_ShopGroup.ShopDialogueRoot != null
            ? m_ShopGroup.ShopDialogueRoot
            : m_ShopGroup.ShopDialogueParent;

        if (m_ShopGroup.PurchaseButton == null)
        {
            RectTransform purchaseRect = FindSettingChildRect(root, "PurchaseButton");
            if (purchaseRect != null)
                m_ShopGroup.PurchaseButton = purchaseRect.GetComponent<Button>();
        }

        if (m_ShopGroup.PurchaseButtonLabel == null && m_ShopGroup.PurchaseButton != null)
            m_ShopGroup.PurchaseButtonLabel = m_ShopGroup.PurchaseButton.GetComponentInChildren<TMP_Text>(true);
    }

    void UpdateShopPurchaseShortcutPresentation()
    {
        if (!m_IsShowShopDialogue)
            return;

        ResolveShopPurchaseButtonReferences();
        if (m_ShopGroup.PurchaseButtonLabel != null)
        {
            TMP_Text label = m_ShopGroup.PurchaseButtonLabel;
            if (!m_ShopPurchaseOriginalTmpLabels.ContainsKey(label))
                m_ShopPurchaseOriginalTmpLabels[label] = StripShopPurchaseShortcutPrefix(label.text);

            string baseLabel = BuildInventoryHudCopy.Purchase(m_CurrentLanguage);
            if (IsGamepadActive)
            {
                string rightTrigger = GetInputGlyphTagFor(
                    BuiltInKeyBindingAction.BuildCameraRotate, false);
                string leftTrigger = GetInputGlyphTagFor(
                    BuiltInKeyBindingAction.BuildAnchorSnap, false);
                if (string.IsNullOrEmpty(rightTrigger)) rightTrigger = "RT";
                if (string.IsNullOrEmpty(leftTrigger)) leftTrigger = "LT";
                label.text = $"{rightTrigger}\u30fb{leftTrigger} {baseLabel}";
            }
            else
            {
                label.text = baseLabel;
            }
            return;
        }

        Text legacyLabel = m_ShopGroup.PurchaseButton != null
            ? m_ShopGroup.PurchaseButton.GetComponentInChildren<Text>(true)
            : null;
        if (legacyLabel == null)
            return;

        if (!m_ShopPurchaseOriginalLegacyLabels.ContainsKey(legacyLabel))
            m_ShopPurchaseOriginalLegacyLabels[legacyLabel] = StripShopPurchaseShortcutPrefix(legacyLabel.text);

        string legacyBaseLabel = m_ShopPurchaseOriginalLegacyLabels[legacyLabel];
        legacyLabel.text = IsGamepadActive ? $"(RT\u30fbLT) {legacyBaseLabel}" : legacyBaseLabel;
    }

    void RestoreShopPurchaseShortcutPresentation()
    {
        ResolveShopPurchaseButtonReferences();

        if (m_ShopGroup.PurchaseButtonLabel != null &&
            m_ShopPurchaseOriginalTmpLabels.TryGetValue(m_ShopGroup.PurchaseButtonLabel, out string label))
        {
            m_ShopGroup.PurchaseButtonLabel.text = label;
        }

        Text legacyLabel = m_ShopGroup.PurchaseButton != null
            ? m_ShopGroup.PurchaseButton.GetComponentInChildren<Text>(true)
            : null;
        if (legacyLabel != null && m_ShopPurchaseOriginalLegacyLabels.TryGetValue(legacyLabel, out string legacyLabelText))
            legacyLabel.text = legacyLabelText;
    }

    string StripShopPurchaseShortcutPrefix(string label)
    {
        const string shortcut = "(RT\u30fbLT)";
        if (string.IsNullOrWhiteSpace(label))
            return string.Empty;

        string trimmed = label.Trim();
        return trimmed.StartsWith(shortcut, StringComparison.Ordinal)
            ? trimmed.Substring(shortcut.Length).TrimStart()
            : trimmed;
    }

    void UpdatePlayCardRuleDecisionShortcutPresentation()
    {
        ModelUICameraCtrl.PlayCardUI playCard = CameraManager.Instance?.ModelUICameraCtrl?.PlayCard;
        if (playCard == null)
            return;

        TMP_Text label = playCard.RuleDecisionLabel;
        if (label == null && playCard.RuleDecision != null)
        {
            label = playCard.RuleDecision.GetComponentInChildren<TMP_Text>(true);
            playCard.RuleDecisionLabel = label;
        }

        if (label == null)
            return;

        if (!m_PlayCardRuleDecisionOriginalLabels.ContainsKey(label))
            m_PlayCardRuleDecisionOriginalLabels[label] = StripPlayCardRuleDecisionShortcut(label.text);

        bool showShortcut = IsGamepadActive && IsRendererGroupVisible(playCard.RuleGroup);
        string baseLabel = m_PlayCardRuleDecisionOriginalLabels[label];
        label.text = showShortcut ? $"{baseLabel}\n(RT LT)" : baseLabel;
    }

    string StripPlayCardRuleDecisionShortcut(string label)
    {
        const string shortcut = "\n(RT LT)";
        if (string.IsNullOrEmpty(label))
            return string.Empty;

        string normalized = label.Replace("\r\n", "\n");
        return normalized.EndsWith(shortcut, StringComparison.Ordinal)
            ? normalized.Substring(0, normalized.Length - shortcut.Length)
            : normalized;
    }

    void OnGameplayMenuUiOpened(RectTransform root)
    {
        if (root != null)
            root.SetAsLastSibling();

        ApplyGameplayMenuUiInputLock();

        // 開いた直後は無選択にする（自動選択すると触っていない項目が光って見えるため）。
        // 最初のナビゲーション入力で、記憶していた選択位置へ復帰する。
        ClearNavigationSelectionForFreshOpen(EventSystem.current);
        if (IsSideHudPanelOpen)
        {
            var scope = GetActiveNavigationScopeRoot();
            if (scope != null) m_LastSelectedByScope.Remove(scope.GetInstanceID());
        }
    }

    void ApplyGameplayMenuUiInputLock()
    {
        m_Home_CameraMoveCtrl?.DisableCameraControlForGameplayUi(!IsGamepadActive);

        Casino_CameraMoveCtrl casinoCamera = CameraManager.Instance?.Casino_MainCameraCtrl;
        if (casinoCamera != null)
            casinoCamera.DisableCameraControlForGameplayUi(!IsGamepadActive);
    }

    void RefreshGameplayMenuUiInputLock()
    {
        if (IsGameplayMenuUiActive)
        {
            ApplyGameplayMenuUiInputLock();
            return;
        }

        RestoreGameplayCameraControlAfterModalUiClosed();
    }

    void RestoreGameplayCameraControlAfterModalUiClosed()
    {
        int restoreVersion = ++m_GameplayCameraRestoreVersion;
        TryRestoreGameplayCameraControlAfterModalUiClosed();
        RestoreGameplayCameraControlAfterInputFrameAsync(restoreVersion).Forget();
    }

    async UniTaskVoid RestoreGameplayCameraControlAfterInputFrameAsync(int restoreVersion)
    {
        await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
        if (this == null || restoreVersion != m_GameplayCameraRestoreVersion)
            return;

        TryRestoreGameplayCameraControlAfterModalUiClosed();
    }

    void TryRestoreGameplayCameraControlAfterModalUiClosed()
    {
        if (onOverviewMode || m_isMovingToggleCamera || m_IsMovingToPlanet ||
            IsGrowthCutscenePlaying ||
            IsGameplayMenuUiActive || IsContextMenuVisible || IsSettingOrLanguageDialogueActive() ||
            m_IsGameMenuVisible || m_IsFeedbackVisible || PaintableCanvas.IsAnyPainting ||
            SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying ||
            m_IsNpcTalking || onBuildMode || StartScene.IsAnimation || m_IsRadialMenuVisible)
        {
            return;
        }

        ClearNavigationHover();
        if (EventSystem.current != null)
            EventSystem.current.SetSelectedGameObject(null);

        if (m_OnCasinoScene || IsCasinoPlaying)
        {
            // インタラクト固定カメラ中（プレイカード等の着席中）は
            // カメラ操作を再有効化しない（カーソルロック・カメラ移動の解禁を防ぐ）
            Casino_CameraMoveCtrl casinoCamera = CameraManager.Instance?.Casino_MainCameraCtrl;
            if (casinoCamera != null && !casinoCamera.InteractionFixedCamera)
                casinoCamera.EnableCameraControl();
            return;
        }

        m_Home_CameraMoveCtrl?.EnableCameraControlForGameplay();
    }

    async UniTaskVoid TryRestoreHomeCameraAfterSlideUiEscAsync()
    {
        await UniTask.Yield(PlayerLoopTiming.PostLateUpdate);
        if (this == null) return;
        if (m_OnCasinoScene || IsCasinoPlaying) return;
        if (IsGameplayMenuUiActive) return;
        if (m_IsGameMenuVisible) return;
        if (PaintableCanvas.IsAnyPainting) return;
        if (SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying) return;
        if (onOverviewMode || m_isMovingToggleCamera) return;
        if (m_HomeSceneParentCanvasGroup == null || !m_HomeSceneParentCanvasGroup.gameObject.activeInHierarchy) return;
        m_Home_CameraMoveCtrl?.EnableCameraControlForGameplay();
    }

    void EnableHomeGameplayCameraControl()
    {
        if (m_Home_CameraMoveCtrl == null)
            return;
        if (onOverviewMode || m_isMovingToggleCamera || IsGameplayMenuUiActive ||
            m_IsNpcTalking || IsContextMenuVisible || onBuildMode || StartScene.IsAnimation ||
            PaintableCanvas.IsAnyPainting ||
            SpaceCasino.House.HouseMiniGameHost.IsAnyPlaying)
        {
            return;
        }

        m_Home_CameraMoveCtrl.EnableCameraControlForGameplay();
    }

    bool TryCloseGameplayMenuUiWithAnimation()
    {
        // ShowSettingAction は Update より先に同じ取消入力を受ける。
        // 最前面を閉じた押下を一覧・パネル・ゲームメニューへ続けて流さない。
        if (TryConsumeInventoryHudCancelLatch())
            return true;
        if (TryCancelInventoryHudPriorityLayer())
            return true;

        if (!IsGameplayMenuUiActive)
            return false;

        CloseBuildDialogue(false);
        CloseMiningDialogue(false);
        CloseShopDialogue(false);
        CloseMultiplayerHudDialog(true);

        m_GameplayMenuClosedFrame = Time.frameCount;
        RefreshGameplayMenuUiInputLock();
        return true;
    }

    void SelectFirstGameplayMenuTargetForGamepad()
    {
        if (!IsGamepadActive || EventSystem.current == null)
            return;

        RestoreLastSelectionForActiveScope(EventSystem.current);
    }

    bool WasPointerPressedOutsideDialogue(RectTransform dialogue)
    {
        if (dialogue == null || !WasPointerInteractPressedThisFrame())
            return false;

        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null)
            return false;

        PointerEventData pointerData = new PointerEventData(eventSystem)
        {
            position = ReadUiScreenPosition()
        };

        var results = new List<RaycastResult>();
        eventSystem.RaycastAll(pointerData, results);

        for (int i = 0; i < results.Count; i++)
        {
            Transform hit = results[i].gameObject != null ? results[i].gameObject.transform : null;
            if (hit != null && (hit == dialogue || hit.IsChildOf(dialogue)))
                return false;

            if (m_OasShopBuildDialog != null &&
                m_OasShopBuildDialog.ContainsVisiblePageTarget(results[i].gameObject))
            {
                return false;
            }

            if (IsAvailableSideHudTabHit(hit, m_ShopHudTab, m_SideHudGroup, CanUseSideHudTab(false)) ||
                IsAvailableSideHudTabHit(hit, m_MiningHudTab, m_SideHudGroup, CanUseSideHudTab(true)) ||
                IsAvailableSideHudTabHit(hit, m_MultiplayerHudTab, m_MultiplayerHudGroup, CanUseMultiplayerHudTab()))
            {
                return false;
            }
        }

        return true;
    }

    bool IsAvailableSideHudTabHit(
        Transform hit,
        SideHudTab tab,
        CanvasGroup group,
        bool available)
    {
        if (!available || hit == null || tab == null || !tab.isActiveAndEnabled ||
            tab.Button == null || !tab.Button.gameObject.activeInHierarchy || !tab.Button.IsInteractable() ||
            group == null || !group.gameObject.activeInHierarchy || group.alpha <= 0f ||
            !group.interactable || !group.blocksRaycasts)
        {
            return false;
        }

        Transform tabTransform = tab.transform;
        return hit == tabTransform || hit.IsChildOf(tabTransform);
    }

    void ClearNavigationSelectionInside(RectTransform root)
    {
        EventSystem eventSystem = EventSystem.current;
        GameObject selected = eventSystem != null ? eventSystem.currentSelectedGameObject : null;
        if (root != null && selected != null && IsSameOrChild(selected.transform, root))
            eventSystem.SetSelectedGameObject(null);

        if (root != null && m_NavigationHoveredObject != null && IsSameOrChild(m_NavigationHoveredObject.transform, root))
            ClearNavigationHover();
    }

    // ダイアログ配下のRectMask2Dのキャッシュ。
    // マスクはViewport等の静的な子に付いているため、ダイアログ単位で一度だけ収集すればよい
    readonly Dictionary<RectTransform, RectMask2D[]> m_DialogueRectMaskCache = new Dictionary<RectTransform, RectMask2D[]>();

    /// <summary>
    /// ダイアログ配下のRectMask2Dを一括で有効/無効化する。
    /// UGUIのClipperRegistry.Cullは有効なクリッパー全てを毎フレーム実行するため、
    /// 画面外に隠れているダイアログのマスクは無効化してクリップ処理を止める。
    /// </summary>
    void SetDialogueRectMasksEnabled(RectTransform dialogue, bool enabled)
    {
        if (dialogue == null)
            return;

        if (!m_DialogueRectMaskCache.TryGetValue(dialogue, out RectMask2D[] masks))
        {
            masks = dialogue.GetComponentsInChildren<RectMask2D>(true);
            m_DialogueRectMaskCache[dialogue] = masks;
        }

        for (int i = 0; i < masks.Length; i++)
        {
            if (masks[i] != null)
                masks[i].enabled = enabled;
        }
    }

    void AnimateGameplayDialogueClosed(RectTransform dialogue, Vector2 startPosition, float duration)
    {
        if (dialogue == null)
            return;

        dialogue.DOKill();
        dialogue.DOAnchorPos(startPosition, duration).SetEase(Ease.OutQuad)
            .OnComplete(() => SetDialogueRectMasksEnabled(dialogue, false));
    }

    void CloseBuildDialogue(bool refreshInputLock = true)
    {
        if (!m_IsShowBuildDialogue)
            return;
        m_BuildDialogueCts?.Cancel();
        AnimateGameplayDialogueClosed(
            m_BuildGroup.BuildDialogueParent,
            m_BuildGroup.BuildDialogueStartPosition,
            m_BuildGroup.BuildDialogueOpenDelay);
        m_IsShowBuildDialogue = false;
        m_OasShopBuildDialog?.SetVisible(false);
        HideBuildInventoryHud(true);
        // ショップはメニュー内ページ化され建築UIと同時表示されないため、ショップ側への退避分岐は廃止
        m_ItemSliderCtrl?.ReturnToBase(m_BuildGroup.BuildDialogueOpenDelay);
        ReturnInteractionPromptToBase(m_BuildGroup.BuildDialogueOpenDelay);
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionInside(m_BuildGroup.BuildDialogueParent);

        if (refreshInputLock)
        {
            m_GameplayMenuClosedFrame = Time.frameCount;
            RefreshGameplayMenuUiInputLock();
        }
    }

    void CloseMiningDialogue(bool refreshInputLock = true)
    {
        if (!m_IsShowMiningDialogue)
            return;
        m_MiningDialogueCts?.Cancel();

        // 次回オープン時にカルテを未選択状態から始める
        ShowMiningDetailPlaceholder();
        AnimateServiceDialogueClosed(true);
        m_IsShowMiningDialogue = false;
        RefreshMockBHudPresentation();
        SetInventorySliderPanelSuppressed(false);
        UpdateServiceTutorialSuppression();
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionInside(m_MiningGroup.MiningDialogueParent);

        if (refreshInputLock)
        {
            m_GameplayMenuClosedFrame = Time.frameCount;
            RefreshGameplayMenuUiInputLock();
        }

        // 階層型動線：メニューが開いたままなら、ページを閉じてメニューホームへ戻す
        ShowGameMenuHomeAfterPageClosed();
    }

    void CloseShopDialogue(bool refreshInputLock = true)
    {
        m_RabbitShopId = -1;
        m_ShopSelectedQuantity = 1;
        m_ShopHudSelectedDataIndex = -1;
        m_ShopHudPreviousDisplayIndex = -1;
        StopShopRefreshDisplay();
        m_ShopSideLayout?.SetShopRefreshFoldChangedHandler(null);
        if (!m_IsShowShopDialogue)
            return;
        m_ShopDialogueCts?.Cancel();
        DismissShopPurchaseConfirmation();
        RestoreShopPurchaseShortcutPresentation();

        // 次回オープン時に前回選択していた商品が復元されないよう、選択中アイテムをクリアする
        m_ShopGroup.TargetShopIconCtrl = null;
        m_ShopGroup.TargetSlotIndex = -1;

        // 台帳方式では右ペインは常設のため、非表示にせず未選択状態へ戻す
        ApplyShopSelectionToRows();
        ShowShopDetailsPlaceholder();

        AnimateServiceDialogueClosed(false);
        m_IsShowShopDialogue = false;
        m_OasShopBuildDialog?.SetVisible(false);
        RefreshMockBHudPresentation();
        SetInventorySliderPanelSuppressed(false);
        UpdateServiceTutorialSuppression();

        // ショップはメニュー内ページ化されHUDを覆わないため、
        // アイテムスライダー／インタラクトプロンプトの退避連動は廃止した
        InvalidateNavigationTargetCache();
        ClearNavigationSelectionInside(m_ShopGroup.ShopDialogueParent);

        if (refreshInputLock)
        {
            m_GameplayMenuClosedFrame = Time.frameCount;
            RefreshGameplayMenuUiInputLock();
        }

        // 階層型動線：メニューが開いたままなら、ページを閉じてメニューホームへ戻す
        ShowGameMenuHomeAfterPageClosed();
    }

    void ForceHideBuildDialogue()
    {
        m_BuildDialogueCts?.Cancel();
        CloseBuildDialogue(false);
    }

    void ForceHideMiningDialogue()
    {
        CloseMiningDialogue(false);
    }

    void ForceHideShopDialogue()
    {
        CloseShopDialogue(false);
    }

    /// <summary>
    /// NPC インタラクション検出（カメラ操作中のみ有効）
    /// </summary>
    void DetectNpcInteraction()
    {
        if (IsInsideVisitHouse) { DetectVisitHouseInteriorInteraction(); return; }
        if (m_CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld || IsAtSnagonPlanet)
        { DetectRabbitHomeworldInteraction(); return; }
        // カジノ惑星の操作案内は卓セッションが管理する。ホーム側の検出で消さない。
        if (IsAtCasinoPlanet) return;
        if (m_IsNpcTalking) return;
        // カジノゲームプレイ中はNPC検出を完全停止する（プロンプト非表示＋クリック無効）。
        // 表示中の「Play <NPC名>」プロンプトが残らないよう明示的に隠す。
        if (IsCasinoPlaying)
        {
            HideInteractionPrompt();
            return;
        }
        if (m_Home_CameraMoveCtrl == null) return;
        if (m_MainCamera == null) return;

        Vector2 mousePos = ReadWorldInteractionScreenPosition();
        Ray ray = m_MainCamera.ScreenPointToRay(mousePos);
        m_LastNpcInteractionRay = ray;
        m_HasLastNpcInteractionRay = true;

        float interactionDistance = Mathf.Max(0.1f, m_NpcInteractionDistance);
        if (Physics.Raycast(ray, out RaycastHit hit, interactionDistance, m_NpcLayer, QueryTriggerInteraction.Collide))
        {
            SpaceCasino.NPC.NPCBrain brain = hit.collider.GetComponentInParent<SpaceCasino.NPC.NPCBrain>();
            string npcId = brain != null ? brain.RuntimeData?.NpcId : hit.collider.gameObject.name;

            NpcDataSO npcData = NpcSpawnManager.Instance?.GetNpcData(npcId);
            string displayName = npcData != null
                ? npcData.GetDisplayName((int)m_CurrentLanguage)
                : npcId;

            DisplayInteractionPrompt(displayName, InteractPromptKind.Npc,
                brain != null ? brain.gameObject : hit.collider.gameObject);

            if (WasInteractPressedThisFrame())
            {
                // UI ボタンの上ではなくワールド上をクリックしたときのみ会話開始
                // （InteractionPrompt などの非インタラクティブな UI は無視する）
                var pointerData = new UnityEngine.EventSystems.PointerEventData(
                    UnityEngine.EventSystems.EventSystem.current) { position = mousePos };
                var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
                UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);
                bool hitInteractableUI = results.Exists(r =>
                    r.gameObject.GetComponent<UnityEngine.UI.Button>() != null ||
                    r.gameObject.GetComponent<UnityEngine.UI.Toggle>() != null ||
                    r.gameObject.GetComponent<UnityEngine.UI.InputField>() != null ||
                    r.gameObject.GetComponent<TMPro.TMP_InputField>() != null);
                if (!hitInteractableUI)
                {
                    m_NpcDialogueJustStarted = true;
                    StartNpcDialogue(npcId, brain);
                }
            }
        }
        else
        {
            // NPCが未ヒットなら、家の出入口 → ミニゲーム筐体 → お絵描きキャンバス →
            // 漂流スターチップ の順に試す。
            // どれも拾えなければプロンプトを隠す（プロンプト表示権限をここに一本化する）。
            // ⚠️ 家の出入口を先に見ること。屋内では他の 3 つが対象を持たないので順序は
            //    屋外の判定だけに効くが、入口と同じ場所にお絵描きキャンバスを置かれても
            //    入口が勝つようにしておく。
            if (!TryHandleHouseInteraction()
                && !TryHandleMiniGameInteraction()
                && !TryHandleCanvasInteraction()
                && !TryHandleStarChipDriftInteraction())
            {
                HideInteractionPrompt();
            }
        }
    }

    /// <summary>
    /// 漂流してきたスターチップの塊を狙っているかを判定し、狙っていればプロンプトを出す。
    /// インタラクト入力で取得する。狙っているあいだ true を返す。
    /// <see cref="DetectNpcInteraction"/> の未ヒット分岐からのみ呼ぶ。
    ///
    /// ⚠️ 塊にはコライダーが無いので <see cref="Physics.Raycast"/> では拾えない。
    ///    コライダーを付けると建築配置レイ（距離無限）に当たり、セーブへ誤配置が書かれる。
    ///    判定は <see cref="StarChipDrift.RaycastCluster"/> のレイと球の交差で行う。
    /// </summary>
    bool TryHandleStarChipDriftInteraction()
    {
        // 描画モード中・ビルドモード中・UIがカメラを占有中は無効。
        // ⚠️ m_IsMovingToPlanet と IsGrowthCutscenePlaying は、実際には Update 側の
        //    IsCinematicInputBlocked が先に return するのでここへは来ない（＝止め役はあちら）。
        //    隣の TryHandleCanvasInteraction と条件をそろえるために残しているだけで、
        //    上流のガードを緩めてよい根拠にはならない。
        if (PaintableCanvas.IsAnyPainting) return false;
        if (onBuildMode) return false;
        if (IsCameraControlBlockedByUi) return false;
        if (m_IsMovingToPlanet) return false;
        if (IsGrowthCutscenePlaying) return false;
        if (m_MainCamera == null) return false;

        StarChipDrift drift = ResolveStarChipDrift();
        if (drift == null || drift.ActiveAmount <= 0) return false;

        Vector2 mousePos = ReadWorldInteractionScreenPosition();
        Ray ray = m_MainCamera.ScreenPointToRay(mousePos);
        float interactionDistance = Mathf.Max(0.1f, m_NpcInteractionDistance);
        if (!drift.RaycastCluster(ray, interactionDistance)) return false;

        string label = string.Format(
            GetLocalizedCasinoText(m_StarChipDriftPromptFormat, "スターチップ {0}"),
            drift.ActiveAmount.ToString("N0"));
        DisplayInteractionPrompt(label, InteractPromptKind.Collect, drift.gameObject);

        if (WasInteractPressedThisFrame())
        {
            // ワールド上のクリックのみ（インタラクティブUI上のクリックは無視）
            var pointerData = new UnityEngine.EventSystems.PointerEventData(
                UnityEngine.EventSystems.EventSystem.current) { position = mousePos };
            var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);
            bool hitInteractableUI = results.Exists(r =>
                r.gameObject.TryGetComponent<UnityEngine.UI.Button>(out _) ||
                r.gameObject.TryGetComponent<UnityEngine.UI.Toggle>(out _) ||
                r.gameObject.TryGetComponent<UnityEngine.UI.InputField>(out _) ||
                r.gameObject.TryGetComponent<TMPro.TMP_InputField>(out _));
            if (!hitInteractableUI)
            {
                HideInteractionPrompt();
                drift.CollectByPlayer();
            }
        }
        return true;
    }

    /// <summary>
    /// 漂流スターチップの管理役を解決する。シーンに 1 つしか無い前提でキャッシュする。
    /// ⚠️ 破棄済みを掴んだままにしないよう、Unity の null 判定でキャッシュを捨て直すこと。
    /// </summary>
    StarChipDrift ResolveStarChipDrift()
    {
        if (m_StarChipDrift == null)
            m_StarChipDrift = FindAnyObjectByType<StarChipDrift>();
        return m_StarChipDrift;
    }

    /// <summary>
    /// 家のミニゲーム筐体をレイキャストし、ホバー中ならプロンプト表示、
    /// インタラクト入力でミニゲームを開く。筐体をホバー中なら true を返す。
    /// <see cref="DetectNpcInteraction"/> の NPC 未ヒット分岐からのみ呼ぶ。
    ///
    /// ⚠️ 屋外でも拾えるままにしておくこと。筐体は家の中専用（PlaceArea = Indoor）だが、
    ///    ここで屋内に限ると、仕様変更で屋外に置けるようになった瞬間に「置けるのに
    ///    遊べない」置物になる。置ける場所を決めるのは <see cref="IsBuildObjectPlaceableHere"/>
    ///    ただ 1 か所にする。
    /// </summary>
    bool TryHandleMiniGameInteraction()
    {
        // 条件は隣の TryHandleCanvasInteraction と同じ。
        // ⚠️ 遊んでいる最中は IsCameraControlBlockedByUi に
        //    HouseMiniGameHost.IsAnyPlaying が入っているので、ここで別に見なくてよい。
        if (PaintableCanvas.IsAnyPainting) return false;
        if (onBuildMode) return false;
        if (IsCameraControlBlockedByUi) return false;
        if (m_IsMovingToPlanet) return false;
        if (IsGrowthCutscenePlaying) return false;
        if (m_MainCamera == null) return false;

        Vector2 mousePos = ReadWorldInteractionScreenPosition();
        Ray ray = m_MainCamera.ScreenPointToRay(mousePos);
        float interactionDistance = Mathf.Max(0.1f, m_NpcInteractionDistance);

        int buildLayerMask = LayerMask.GetMask("BuildObject");
        if (!Physics.Raycast(ray, out RaycastHit hit, interactionDistance, buildLayerMask,
                QueryTriggerInteraction.Collide))
        {
            return false;
        }

        // 筐体（HouseArcadeCabinet）を親へ辿って探す。個々のゲーム（HouseMiniGameBase）は
        // インタラクト対象ではなく、筐体のメニューから選ぶ。
        SpaceCasino.House.HouseArcadeCabinet terminal = null;
        for (Transform current = hit.collider.transform; current != null; current = current.parent)
        {
            if (current.TryGetComponent(out terminal)) break;
        }
        if (terminal == null) return false;

        DisplayInteractionPrompt(terminal.InteractionPrompt, InteractPromptKind.CasinoGame, terminal.gameObject);

        if (!WasInteractPressedThisFrame()) return true;

        // ワールド上のクリックのみ（インタラクティブUI上のクリックは無視）。
        // 判定は TryHandleCanvasInteraction と同じ。
        var pointerData = new UnityEngine.EventSystems.PointerEventData(
            UnityEngine.EventSystems.EventSystem.current) { position = mousePos };
        var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
        UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);
        bool hitInteractableUI = results.Exists(r =>
            r.gameObject.TryGetComponent<UnityEngine.UI.Button>(out _) ||
            r.gameObject.TryGetComponent<UnityEngine.UI.Toggle>(out _) ||
            r.gameObject.TryGetComponent<UnityEngine.UI.InputField>(out _) ||
            r.gameObject.TryGetComponent<TMPro.TMP_InputField>(out _));
        if (hitInteractableUI) return true;

        HideInteractionPrompt();
        terminal.Open();

        return true;
    }

    /// <summary>
    /// ホーム惑星でお絵描きキャンバスをレイキャストし、ホバー中ならプロンプト表示、
    /// インタラクト入力で描画モードへ入る。キャンバスをホバー中なら true を返す。
    /// DetectNpcInteraction の NPC 未ヒット分岐からのみ呼ぶ。
    /// </summary>
    bool TryHandleCanvasInteraction()
    {
        // 描画モード中・ビルドモード中・UIがカメラを占有中・惑星移動中・緑化演出中は無効
        if (PaintableCanvas.IsAnyPainting) return false;
        if (onBuildMode) return false;
        if (IsCameraControlBlockedByUi) return false;
        if (m_IsMovingToPlanet) return false;
        if (IsGrowthCutscenePlaying) return false;
        if (m_MainCamera == null) return false;

        Vector2 mousePos = ReadWorldInteractionScreenPosition();
        Ray ray = m_MainCamera.ScreenPointToRay(mousePos);
        float interactionDistance = Mathf.Max(0.1f, m_NpcInteractionDistance);

        int buildLayerMask = LayerMask.GetMask("BuildObject");
        if (!Physics.Raycast(ray, out RaycastHit hit, interactionDistance, buildLayerMask, QueryTriggerInteraction.Collide))
            return false;

        PaintableCanvas canvas = null;
        for (Transform current = hit.collider.transform; current != null; current = current.parent)
        {
            if (current.TryGetComponent<PaintableCanvas>(out canvas))
                break;
        }
        if (canvas == null) return false;

        DisplayInteractionPrompt(canvas.InteractionPrompt, InteractPromptKind.CasinoGame, canvas.gameObject);

        if (WasInteractPressedThisFrame())
        {
            // ワールド上のクリックのみ（インタラクティブUI上のクリックは無視）
            var pointerData = new UnityEngine.EventSystems.PointerEventData(
                UnityEngine.EventSystems.EventSystem.current) { position = mousePos };
            var results = new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
            UnityEngine.EventSystems.EventSystem.current.RaycastAll(pointerData, results);
            bool hitInteractableUI = results.Exists(r =>
                r.gameObject.TryGetComponent<UnityEngine.UI.Button>(out _) ||
                r.gameObject.TryGetComponent<UnityEngine.UI.Toggle>(out _) ||
                r.gameObject.TryGetComponent<UnityEngine.UI.InputField>(out _) ||
                r.gameObject.TryGetComponent<TMPro.TMP_InputField>(out _));
            if (!hitInteractableUI)
            {
                HideInteractionPrompt();
                canvas.EnterPaintMode();
            }
        }
        return true;
    }

    /// <summary>
    /// NPC会話を開始する
    /// </summary>
    public void StartNpcDialogue(string npcId) => StartNpcDialogue(npcId, null);

    /// <summary>
    /// NPC会話を開始する（話しかけた個体を指定する版）。
    ///
    /// ⚠️ 同じ NpcId の個体は群れで複数湧く（NpcSpawnManager.SpawnNpcGroup）。
    ///    Id だけで探すと「最初に見つかった個体」が会話状態になり、実際に目の前にいる個体は
    ///    歩き続け、捕獲まで別の個体に飛ぶ。インタラクトで当たった NPCBrain をここへ渡すこと。
    ///    null のときは Id で探し、複数いればプレイヤーに最も近い個体を選ぶ。
    /// </summary>
    public void StartNpcDialogue(string npcId, SpaceCasino.NPC.NPCBrain targetBrain)
    {
        if (m_IsNpcTalking) return;

        NpcDialogueDataSO dialogueData = m_NpcDialogueDataList.Find(d => d != null && d.NpcId == npcId);
        if (dialogueData == null || dialogueData.StartEntry == null)
        {
            Debug.LogWarning($"[NpcDialogue] Dialogue data not found for NpcId: {npcId}");
            return;
        }

        m_IsNpcTalking         = true;
        SetMockBHudImmediateVisibility(false);
        m_CurrentNpcId         = npcId;
        m_CurrentNpcDialogue   = dialogueData;
        m_IsWaitingChoiceInput = false;
        m_PendingNpcCaptureOnDialogueEnd = false;

        // 台本は開始時に1本だけ引く（原稿 §9-4）。段階は S4 の台本を分けるためだけに使い、
        // S1〜S3 では同じ共通プールから引く（好意的なまま・段階では変えない）
        m_CurrentNpcDialogueStage = SpaceCasino.NPC.NpcLines.CurrentStage;
        NpcDialogueEntry startEntry =
            GetNpcDialogueProgress().SelectStart(dialogueData, m_CurrentNpcDialogueStage)
            ?? dialogueData.StartEntry;
        m_CurrentEntryId       = startEntry.LineId;

        // ドローンのアームアクション演出（NPC会話開始）
        PlayerDroneSignals.RaiseArmAction();

        // カメラ操作停止
        m_Home_CameraMoveCtrl?.DisableCameraControlForDialogue();

        Cursor.lockState = CursorLockMode.None;
        Cursor.visible   = true;

        SetDialogueRelatedUIEnabled(false);

        // NPC を TalkState に移行（話しかけた個体を憶えておき、会話終了と捕獲も同じ個体へ向ける）
        SpaceCasino.NPC.NPCBrain brain = targetBrain != null ? targetBrain : FindNpcBrain(npcId);
        m_CurrentNpcBrain = brain;
        SpaceCasino.Rendering.ScreenEffectsController.SetDialogue(brain != null ? brain.transform : null);
        if (brain != null)
            brain.GoToTalk(m_MainCamera.transform);

        ShowNpcDialogueUI(npcId);
        HideInteractionPrompt();
    }

    /// <summary>
    /// 会話を1ステップ進める。クリック進行・NextButton の両方から呼ばれる。
    /// 選択肢待ち中は無効。
    /// </summary>
    public void AdvanceNpcDialogue()
    {
        if (!m_IsNpcTalking || m_CurrentNpcDialogue == null) return;
        if (m_IsWaitingChoiceInput) return;

        NpcDialogueEntry current = m_CurrentNpcDialogue.GetEntry(m_CurrentEntryId);
        if (current == null || current.IsEnd)
        {
            EndNpcDialogue();
            return;
        }

        if (current.Type == NpcDialogueType.Dialogue)
        {
            string next = current.NextId;

            // [CAPTURE] キーワードで捕獲演出に派生（承諾後の一言があれば先に見せる）
            if (IsCaptureTrigger(next))
            {
                if (!TryShowLineBeforeCapture(next)) TriggerNpcCapture(m_CurrentNpcId);
                return;
            }

            if (string.IsNullOrEmpty(next) || next.ToLowerInvariant() == "end")
            {
                EndNpcDialogue();
                return;
            }
            m_CurrentEntryId = next;
            UpdateNpcDialogueText();
        }
        // Choice タイプのときは選択肢ボタンのみで進行（クリック進行は無効）
    }

    // ── [CAPTURE] キーワード処理 ────────────────────────

    /// <summary>
    /// NextId が捕獲トリガーかどうかを判定する。
    /// "[CAPTURE]" または "[capture]" などの大文字小文字を問わず検出する。
    /// </summary>
    static bool IsCaptureTrigger(string nextId)
    => !string.IsNullOrEmpty(nextId) &&
       nextId.Contains("[CAPTURE]", System.StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 会話を終了してから対象 NPC の捕獲演出を開始する。
    /// </summary>
    void TriggerNpcCapture(string npcId)
    {
        // 先に会話を正常終了（カメラ・カーソル復帰も含む）
        // ⚠️ 保留を先に降ろすこと。EndNpcDialogue は保留を見て自分で捕獲を呼ぶので、
        //    降ろさないと同じ NPC に対して捕獲が二重に走る
        // ⚠️ EndNpcDialogue は m_CurrentNpcBrain を捨てるので、捕獲する個体は先に取っておく
        m_PendingNpcCaptureOnDialogueEnd = false;
        SpaceCasino.NPC.NPCBrain brain = m_CurrentNpcBrain;
        EndNpcDialogue();

        StartNpcCapture(npcId, brain);
    }

    /// <summary>
    /// 承諾後の一言（LineId に <c>[CAPTURE]</c> を含む行）を表示し、この会話が閉じたときに
    /// 捕獲へ進むよう仕込む。表示できたら true。
    ///
    /// ⚠️ ここで捕獲へ直行してはいけない。直行すると承諾後の一言が一度も画面に出ない
    ///    （2026-09-03 まで実際にそうなっていた）。行が無い・文が空のときだけ false を返し、
    ///    呼ぶ側が従来どおりその場で捕獲へ進む。
    /// </summary>
    bool TryShowLineBeforeCapture(string captureLineId)
    {
        NpcDialogueEntry consentLine = m_CurrentNpcDialogue?.GetEntry(captureLineId);
        if (consentLine == null || string.IsNullOrEmpty(consentLine.GetText((int)m_CurrentLanguage)))
            return false;

        m_PendingNpcCaptureOnDialogueEnd = true;
        m_CurrentEntryId = captureLineId;
        UpdateNpcDialogueText();
        return true;
    }

    /// <summary>捕獲演出そのものを開始する（会話の終了は呼ぶ側の責任）。</summary>
    void StartNpcCapture(string npcId, SpaceCasino.NPC.NPCBrain brain = null)
    {
        // 会話していた個体が分かっているならその個体を捕獲する（Id 検索は同 Id の別個体に飛ぶ）
        if (brain == null) brain = FindNpcBrain(npcId);
        if (brain != null)
            brain.TriggerCapture();
        else
            Debug.LogWarning($"[NpcDialogue] TriggerCapture: NPCBrain not found for NpcId={npcId}");
    }

    /// <summary>
    /// 旧 NextButton から呼ばれる互換メソッド（AdvanceNpcDialogue にフォワード）
    /// </summary>
    public void OnClickNpcDialogueNext() => AdvanceNpcDialogue();

    /// <summary>
    /// 選択肢ボタンがクリックされたときの処理
    /// </summary>
    public void OnChoiceSelected(int choiceIndex)
    {
        if (!m_IsNpcTalking || m_CurrentNpcDialogue == null) return;
        if (!m_IsWaitingChoiceInput) return;

        NpcDialogueEntry current = m_CurrentNpcDialogue.GetEntry(m_CurrentEntryId);
        if (current == null || current.Type != NpcDialogueType.Choice) return;
        if (choiceIndex < 0 || choiceIndex >= current.Choices.Count) return;

        NpcDialogueChoice choice = current.Choices[choiceIndex];

        HideChoiceButtons();
        m_IsWaitingChoiceInput = false;

        // ⚠️ 選択肢を押したクリックが、同じフレームの進行クリックとして二度目に効くのを防ぐ。
        //    選択肢待ちが解けた直後なので UIcanvasCtrl.Update の進行判定が通ってしまい、
        //    承諾後の一言（05）も断ったあとの一言（06）も1フレームで飛ばされる
        m_NpcDialogueJustStarted = true;

        // [CAPTURE] キーワードで捕獲演出に派生。
        // ⚠️ ここで即座に捕獲へ飛ばさない。飛ばすと承諾後の一言（台本の 05 行）が
        //    一度も画面に出ない（2026-09-03 まで実際にそうなっていた）。
        //    05 を表示し、次の進行＝会話の終了で捕獲する。
        if (IsCaptureTrigger(choice.NextId))
        {
            // 05 行が無い／訳文も日本語も空なら、従来どおりその場で捕獲へ進む
            if (!TryShowLineBeforeCapture(choice.NextId)) TriggerNpcCapture(m_CurrentNpcId);
            return;
        }

        if (choice.IsEnd)
        {
            EndNpcDialogue();
            return;
        }

        m_CurrentEntryId = choice.NextId;
        UpdateNpcDialogueText();
    }

    /// <summary>
    /// NPC会話を終了する
    /// </summary>
    public void EndNpcDialogue()
    {
        SpaceCasino.Rendering.ScreenEffectsController.SetDialogue(null);
        if (!m_IsNpcTalking) return;

        // NPC を会話ステートから解放（終了前にIDを保持）
        string endingNpcId = m_CurrentNpcId;

        // 承諾後の一言を出し終えた（あるいは途中で閉じられた）なら、閉じたあとに捕獲へ進む。
        // ⚠️ ESC などで閉じられても捕獲は取り消さない。同意はもう押されている
        bool captureAfterEnd = m_PendingNpcCaptureOnDialogueEnd;
        m_PendingNpcCaptureOnDialogueEnd = false;

        m_IsNpcTalking         = false;
        m_IsWaitingChoiceInput = false;
        m_CurrentNpcDialogue   = null;
        m_CurrentEntryId       = null;
        m_CurrentNpcId         = null;
        m_CurrentNpcDialogueStage = 0;

        HideNpcDialogueUI();
        SetMockBHudImmediateVisibility(true);
        SetDialogueRelatedUIEnabled(true);

        // カメラ操作・カーソルを会話前の状態に復帰
        // 会話終了後はカーソル表示の通常状態に戻す（カメラロックはしない）
        m_Home_CameraMoveCtrl?.DisableCameraControlForDialogue();

        // 会話に入れた個体そのものを戻す（Id 検索だと同 Id の別個体が返り、話していた個体が
        // TalkState に残って立ち尽くす）
        SpaceCasino.NPC.NPCBrain brain = m_CurrentNpcBrain != null ? m_CurrentNpcBrain : FindNpcBrain(endingNpcId);
        m_CurrentNpcBrain = null;
        brain?.ExitTalk();

        // ⚠️ 会話の後始末を全部終えてから捕獲を始めること。ExitTalk より前に呼ぶと
        //    TalkState への復帰と CaptureState への遷移が同じフレームで競合する
        if (captureAfterEnd) StartNpcCapture(endingNpcId, brain);
    }

    // ── UI 表示 / 非表示 ──────────────────────────────

    void ShowNpcDialogueUI(string npcId)
    {
        if (m_NpcDialogueGroup.DialogueParent == null) return;
        var frame = m_NpcDialogueGroup.Layout != null ? m_NpcDialogueGroup.Layout.Frame :
            m_NpcDialogueGroup.DialogueParent.Find("BackGround") as RectTransform;
        m_NpcDialogueGroup.Layout = CompactNpcDialogueLayout.Configure(frame,
            m_NpcDialogueGroup.NpcNameTMP, m_NpcDialogueGroup.LineTMP, m_NpcDialogueGroup.ChoiceContainer,
            m_NpcDialogueGroup.ChoiceButtons, m_NpcDialogueGroup.NextButton);
        if (m_NpcDialogueGroup.Layout != null)
        {
            m_NpcDialogueGroup.Layout.Frame.SetAsLastSibling();
            m_NpcDialogueGroup.Layout.BodyClicked.RemoveListener(OnClickNpcDialogueNext);
            m_NpcDialogueGroup.Layout.BodyClicked.AddListener(OnClickNpcDialogueNext);
        }

        NpcDataSO npcData = NpcSpawnManager.Instance?.GetNpcData(npcId);
        if (m_NpcDialogueGroup.NpcNameTMP != null)
        {
            string displayName = npcData != null
                ? npcData.GetDisplayName((int)m_CurrentLanguage)
                : npcId;
            m_NpcDialogueGroup.NpcNameTMP.text = displayName;
            // 長い種族名も名前欄の1行に収め、本文への折り返しを防ぐ。
            m_NpcDialogueGroup.NpcNameTMP.textWrappingMode = TextWrappingModes.NoWrap;
            m_NpcDialogueGroup.NpcNameTMP.enableAutoSizing = true;
            // 未翻訳の名前は日本語へ戻るため、フォントも表示名に合わせる。
            LocalizationLanguage nameLanguage = npcData != null && displayName == npcData.NameJP
                ? LocalizationLanguage.JP : m_CurrentLanguage;
            TMP_FontAsset nameFont = m_FontSettings?.GetFont(nameLanguage);
            if (nameFont != null) m_NpcDialogueGroup.NpcNameTMP.font = nameFont;
        }

        // 選択肢ボタンのイベントを登録
        RegisterChoiceButtonEvents();

        string displayedStartId = m_CurrentEntryId;
        UpdateNpcDialogueText();

        m_NpcDialogueGroup.DialogueParent.gameObject.SetActive(true);
        InvalidateNavigationTargetCache();
        if (m_NpcDialogueGroup.DialogueCanvasGroup != null)
        {
            m_NpcDialogueGroup.DialogueCanvasGroup.alpha          = 1f;
            m_NpcDialogueGroup.DialogueCanvasGroup.interactable   = true;
            m_NpcDialogueGroup.DialogueCanvasGroup.blocksRaycasts = true;
        }

        // 候補を選んだだけでは既読にしない。先頭本文がTMPへ反映され、UIが表示された時点で確定する。
        if (m_IsNpcTalking && m_NpcDialogueGroup.LineTMP != null && m_CurrentNpcDialogue != null
            && m_CurrentEntryId == displayedStartId)
        {
            GetNpcDialogueProgress().MarkShown(
                m_CurrentNpcDialogue, m_CurrentNpcDialogueStage, displayedStartId);
        }
    }

    NpcDialogueProgress GetNpcDialogueProgress()
    {
        m_NpcDialogueProgress ??= new NpcDialogueProgress();
        return m_NpcDialogueProgress;
    }

    void HideNpcDialogueUI()
    {
        if (m_NpcDialogueGroup.DialogueParent == null) return;
        HideChoiceButtons();
        m_NpcDialogueGroup.DialogueParent.gameObject.SetActive(false);
        InvalidateNavigationTargetCache();
        if (m_NpcDialogueGroup.DialogueCanvasGroup != null)
        {
            m_NpcDialogueGroup.DialogueCanvasGroup.interactable   = false;
            m_NpcDialogueGroup.DialogueCanvasGroup.blocksRaycasts = false;
        }
    }

    void UpdateNpcDialogueText()
    {
        if (m_CurrentNpcDialogue == null) return;

        NpcDialogueEntry entry = m_CurrentNpcDialogue.GetEntry(m_CurrentEntryId);
        if (entry == null)
        {
            EndNpcDialogue();
            return;
        }

        if (m_NpcDialogueGroup.LineTMP != null)
        {
            TextMeshProUGUI line = m_NpcDialogueGroup.LineTMP;
            string rawText = entry.GetText((int)m_CurrentLanguage);
            line.text = rawText;
        }

        // 選択肢表示
        if (entry.Type == NpcDialogueType.Choice && entry.Choices.Count > 0)
        {
            m_IsWaitingChoiceInput = true;
            ShowChoiceButtons(entry);
        }
        else
        {
            m_IsWaitingChoiceInput = false;
            HideChoiceButtons();
        }
        m_NpcDialogueGroup.Layout?.Refresh();
    }

    // ── 選択肢ボタン制御 ─────────────────────────────

    void RegisterChoiceButtonEvents()
    {
        if (m_NpcDialogueGroup.ChoiceButtons == null) return;
        for (int i = 0; i < m_NpcDialogueGroup.ChoiceButtons.Length; i++)
        {
            int idx = i;
            var btn = m_NpcDialogueGroup.ChoiceButtons[i];
            if (btn == null) continue;
            btn.onClick.RemoveAllListeners();
            btn.onClick.AddListener(() => OnChoiceSelected(idx));
        }
    }

    void ShowChoiceButtons(NpcDialogueEntry entry)
    {
        if (m_NpcDialogueGroup.ChoiceButtons == null) return;
        int langIndex = (int)m_CurrentLanguage;

        for (int i = 0; i < m_NpcDialogueGroup.ChoiceButtons.Length; i++)
        {
            var btn = m_NpcDialogueGroup.ChoiceButtons[i];
            if (btn == null) continue;

            if (i < entry.Choices.Count)
            {
                btn.gameObject.SetActive(true);
                var tmp = btn.GetComponentInChildren<TMPro.TextMeshProUGUI>();
                if (tmp != null)
                    tmp.text = entry.Choices[i].GetLabel(langIndex);
            }
            else
            {
                btn.gameObject.SetActive(false);
            }
        }

        // ContentSizeFitter と VerticalLayoutGroup の再計算を確実に伝播させる
        // ChoiceContainer 自身 → 親の順に再計算することで、サイズ変更が画面レイアウトに反映される
        if (m_NpcDialogueGroup.ChoiceContainer != null)
        {
            UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(
                m_NpcDialogueGroup.ChoiceContainer);
            if (m_NpcDialogueGroup.ChoiceContainer.parent is RectTransform parentRect)
                UnityEngine.UI.LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);
        }
    }

    void HideChoiceButtons()
    {
        if (m_NpcDialogueGroup.ChoiceButtons == null) return;
        foreach (var btn in m_NpcDialogueGroup.ChoiceButtons)
            btn?.gameObject.SetActive(false);
        m_NpcDialogueGroup.Layout?.Refresh();
    }

    // ── その他 ──────────────────────────────────────

    void SetDialogueRelatedUIEnabled(bool enabled)
    {
        SetCanvasGroupEnabled(m_BuildGroup.BuildModeParent,        enabled);
        SetCanvasGroupEnabled(m_MiningGroup.MiningDialogueParent,  enabled);
        SetCanvasGroupEnabled(m_ShopGroup.ShopDialogueParent,      enabled);
        if (m_GoCasinoButton != null)
            m_GoCasinoButton.interactable = enabled;
    }

    void SetCanvasGroupEnabled(RectTransform target, bool enabled)
    {
        if (target == null) return;
        if (!target.TryGetComponent<CanvasGroup>(out var cg))
            cg = target.gameObject.AddComponent<CanvasGroup>();
        cg.interactable   = enabled;
        cg.blocksRaycasts = enabled;
    }

    /// <summary>
    /// NpcId に対応する NPCBrain をシーンから検索する。
    /// </summary>
    SpaceCasino.NPC.NPCBrain FindNpcBrain(string npcId)
    {
        if (string.IsNullOrEmpty(npcId)) return null;
        var brains = UnityEngine.Object.FindObjectsByType<SpaceCasino.NPC.NPCBrain>(
            FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        // 同 Id の個体が複数いるときは、プレイヤー（カメラ）に最も近い個体を選ぶ。
        // 話しかけた個体そのものは StartNpcDialogue(npcId, brain) で渡すのが本筋で、これは保険
        Vector3 origin = m_MainCamera != null ? m_MainCamera.transform.position : Vector3.zero;
        SpaceCasino.NPC.NPCBrain nearest = null;
        float nearestSqr = float.MaxValue;
        foreach (var b in brains)
        {
            if (b.RuntimeData?.NpcId != npcId) continue;
            float sqr = (b.transform.position - origin).sqrMagnitude;
            if (sqr < nearestSqr) { nearestSqr = sqr; nearest = b; }
        }
        return nearest;
    }

    /// <summary>
    /// インタラクト案内の書式へ対象名を差し込む。
    ///
    /// ⚠️ 書式の取り違え（翻訳側で {0} が落ちている・{1} が足されている等）で
    ///    表示ごと落とさないこと。案内が出ないと「そもそも押せる物なのか」が分からなくなる。
    ///    書式が壊れていたら対象名だけを出して先へ進む。
    ///
    /// ⚠️ {0} の欠落は例外にならない。string.Format は余った引数を黙って捨てるので、
    ///    "話す"（{0} なし）を渡すと例外も警告も無いまま対象名が消えた文字列が出る。
    ///    try/catch だけでは半分しか守れないため、含まれているかを自分で確かめる。
    /// </summary>
    static string FormatInteractionPrompt(string format, string prompt)
    {
        if (string.IsNullOrEmpty(format)) return prompt;

        // ⚠️ エスケープを外してから探すこと。"{{0}}" は string.Format では
        //    「リテラルの {0}」を意味するので、部分文字列としては一致しても
        //    対象名は差し込まれない（例外にもならない）。
        if (!format.Replace("{{", string.Empty).Replace("}}", string.Empty).Contains("{0}"))
        {
            Debug.LogWarning(
                $"[UIcanvasCtrl] インタラクト案内の書式に {{0}} がありません（\"{format}\"）。" +
                "対象名だけを表示します。翻訳側でプレースホルダーが消えていないか確認してください。");
            return prompt;
        }

        try
        {
            return string.Format(format, prompt);
        }
        catch (FormatException)
        {
            Debug.LogWarning(
                $"[UIcanvasCtrl] インタラクト案内の書式が壊れています（\"{format}\"）。対象名だけを表示します。");
            return prompt;
        }
    }

    public void DisplayInteractionPrompt(
        string prompt,
        InteractPromptKind kind = InteractPromptKind.Npc,
        GameObject target = null,
        InputAction action = null)
    {
        // 対象種別に応じて書式を切り替える（多言語は TextDataSO で解決）。
        // ⚠️ フォールバックの既定値も日本語にすること。以前は動詞だけを英語の固定値
        //    （"Enter" など）で持っていたため、TextDataSO 未配線のまま日本語で遊ぶと
        //    「Enter 家」と表示されていた。
        string format;
        switch (kind)
        {
            case InteractPromptKind.TableSeat:
                format = m_InteractionPromptGuideView?.GetTableSeatFormat(m_CurrentLanguage) ?? "着席する {0}";
                break;
            case InteractPromptKind.CasinoGame:
                format = GetLocalizedCasinoText(m_InteractFormatPlay, "プレイ {0}");
                break;
            case InteractPromptKind.Collect:
                format = GetLocalizedCasinoText(m_InteractFormatCollect, "拾う {0}");
                break;
            case InteractPromptKind.DoorEnter:
                format = GetLocalizedCasinoText(m_InteractFormatEnter, "入る {0}");
                break;
            case InteractPromptKind.DoorExit:
                format = GetLocalizedCasinoText(m_InteractFormatExit, "出る {0}");
                break;
            default:
                format = GetLocalizedCasinoText(m_InteractFormatTalk, "話す {0}");
                break;
        }

        string formattedPrompt = FormatInteractionPrompt(format, prompt);

        if (HasSavedInteractionPromptGuide)
        {
            SetInteractionPromptGuideContext(formattedPrompt, target, action);
            SetInteractionReticle(kind);
            return;
        }

        InteractionPrompt.text = formattedPrompt;

        // ⚠️ フォントもここで当てること。この表示はコードで文言を差し込む動的テキストなので
        //    MultilingualText の対象にできず、シーンで焼いた日本語フォントのまま残る。
        ApplyLocalizedFont(InteractionPrompt);

        // 表示位置：カジノゲームは CancelUI と同じアンカー位置、NPCは基準位置＋退避オフセット
        EnsureInteractionPromptBaseCaptured();
        RectTransform promptRect = InteractionPromptRootRect;
        if (promptRect != null)
        {
            // 「拾う」はホーム惑星のワールド対象なので NPC と同じ位置に出す
            promptRect.anchoredPosition = kind is InteractPromptKind.CasinoGame or InteractPromptKind.TableSeat
                ? m_InteractionPromptCasinoAnchoredPos
                : m_InteractionPromptBaseAnchoredPos + m_InteractionPromptSlideOffset;
        }

        if (m_InteractionPromptRoot != null)
            m_InteractionPromptRoot.SetActive(true);
        else
            InteractionPrompt.gameObject.SetActive(true);

        // ルートを表示してからキー表記を更新する（更新側はルート非表示中は処理を省略するため）
        UpdateInteractionPromptKeyLabel();
        SetInteractionReticle(kind);
    }

    public void HideInteractionPrompt()
    {
        // ルートが既に非表示でも、前の対象のアイコンを残さない。
        SetInteractionReticle(null);
        if (HasSavedInteractionPromptGuide)
        {
            ClearInteractionPromptGuideContext();
            return;
        }
        if (m_InteractionPromptRoot != null)
        {
            if (!m_InteractionPromptRoot.activeSelf) return;
            m_InteractionPromptRoot.SetActive(false);
            return;
        }

        if (!InteractionPrompt.gameObject.activeSelf) return;
        InteractionPrompt.gameObject.SetActive(false);
    }

    public void TogglePanelVisibility(GameObject targetPanel)
    {
        if (targetPanel == null) return;

        targetPanel.SetActive(!targetPanel.activeSelf);

        if (targetPanel.transform.parent is RectTransform parentRect)
        {
            LayoutRebuilder.MarkLayoutForRebuild(parentRect);
            LayoutRebuilder.ForceRebuildLayoutImmediate(parentRect);

            if (parentRect.parent is RectTransform grandParentRect)
                LayoutRebuilder.MarkLayoutForRebuild(grandParentRect);
        }
    }

    public async UniTask SetLetterbox(float size, float delay)
    {
        Tween previousTween = m_LetterboxTween;
        m_LetterboxTween = null;
        previousTween?.Kill();
        if (m_Letterbox == null) return;

        Material mat = m_Letterbox.material;
        if (delay <= 0f)
        {
            // 離席時は次の更新を待たず、表示中の帯をその場で畳む。
            mat.SetFloat("_BeltSize", size);
            return;
        }

        Tween tween = DOTween.To(() => mat.GetFloat("_BeltSize"),
            x => mat.SetFloat("_BeltSize", x), size, delay).SetLink(gameObject);
        m_LetterboxTween = tween;
        await tween.ToUniTask(cancellationToken: this.GetCancellationTokenOnDestroy());
        if (ReferenceEquals(m_LetterboxTween, tween)) m_LetterboxTween = null;
    }

    public async UniTask ShowCancelPanel(UnityEvent evt)
    {

        Fixed.CancelSet.Trigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);

        EventTrigger.Entry entry = new EventTrigger.Entry();
        entry.eventID = EventTriggerType.PointerClick;
        entry.callback.AddListener((data) => { evt?.Invoke(); });
        Fixed.CancelSet.Trigger.triggers.Add(entry);

        Fixed.CancelSet.Group.DOKill();
        Fixed.CancelSet.Group.alpha = 0.0f;

        Fixed.CancelSet.Group.gameObject.SetActive(true);
        UpdateChinchiroInputPromptTexts();
        UpdateCancelPromptKeyLabel();
        await UniTask.WaitUntil(() => Fixed.CancelSet.Group.gameObject.activeSelf);

        Tween fadeTw = Fixed.CancelSet.Group.DOFade(1.0f, FixedUI.DISPLAY_DURA);
        await fadeTw.ToUniTask();
    }

    public async UniTask HideCancelPanel()
    {
        Fixed.CancelSet.Trigger.triggers.RemoveAll(entry => entry.eventID == EventTriggerType.PointerClick);

        Fixed.CancelSet.Group.DOKill();

        if (!Fixed.CancelSet.Group.gameObject.activeSelf)
            return;

        if (Fixed.CancelSet.Group.alpha > 0.0f)
        {
            Tween fadeTw = Fixed.CancelSet.Group.DOFade(0.0f, FixedUI.DISPLAY_DURA);
            await fadeTw.ToUniTask();
        }

        Fixed.CancelSet.Group.alpha = 0.0f;
        Fixed.CancelSet.Group.gameObject.SetActive(false);
    }
}
