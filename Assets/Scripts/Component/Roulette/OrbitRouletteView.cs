using System;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace SpaceCasino.Casino
{
    public sealed partial class OrbitRouletteView : MonoBehaviour
    {
        [SerializeField] TMP_FontAsset m_Font;
        [SerializeField] TextAsset m_Japanese;

        enum Line
        {
            Title, BonusNumber, Red, Black, Green, Numbers, Odds, Spin, Leave, Back, Balance, Bet,
            Eligible, Ineligible, Choose, Minimum, BasicOdds, BonusRule, Low, Medium, High,
            Spinning, Pocket, Draw, Skip, Payout, Extra, Net, Next, Refunded, Unsettled, Stake, BalanceCapped,
            InspectMat, WholeTable, ConfirmBet, ConfirmingBet, BetConfirmed
        }

        string[] m_Lines;
        Action<BettingDividend> m_SelectBet;
        Action<int> m_ChangeStake;
        Action m_Spin, m_Next, m_Leave, m_Skip;
        Action<bool> m_FocusMat;
        RectTransform m_Root, m_Panel, m_Bet, m_Odds, m_Live, m_Result;
        TextMeshProUGUI m_Header, m_StakeText, m_BalanceText, m_Hint, m_LiveTitle, m_LiveDetail;
        TextMeshProUGUI m_ResultTitle, m_ResultDetail, m_Net;
        Button m_Minus, m_Plus, m_SpinButton, m_MatButton, m_OddsButton, m_OddsBack;
        Button m_SkipButton, m_NextButton, m_ResultLeave;
        TextMeshProUGUI m_MatButtonLabel, m_SpinButtonLabel;
        Image m_BonusMeter;
        BettingDividend? m_BetChoice;
        int m_MarkedPocket;
        bool m_BetLocked;
        bool m_ReturnFocusToSpin;
        InputAction m_NavigateAction;
        InputAction m_SubmitAction;
        Button m_PageFocus;
        Tween m_ResultTween;
        internal string MinimumStakeNotice => Text(Line.Minimum);

        public void Bind(Camera camera, Action<bool> focusMat, Action<BettingDividend> select, Action<int> changeStake, Action spin,
            Action next, Action leave, Action skip)
        {
            m_FocusMat = focusMat;
            m_SelectBet = select;
            m_ChangeStake = changeStake;
            m_Spin = spin;
            m_Next = next;
            m_Leave = leave;
            m_Skip = skip;
            if (m_Root == null)
            {
                Build();
                BuildMat();
                m_Root.gameObject.SetActive(false);
            }
            m_MatCanvas.worldCamera = camera;
            WatchNavigation();
        }

        public void ShowBet(int pocket)
        {
            m_Root.gameObject.SetActive(true);
            m_Header.text = PocketTitle(pocket);
            m_MarkedPocket = pocket;
            m_MatFocused = false;
            m_BetLocked = false;
            m_ReturnFocusToSpin = false;
            m_MatButtonLabel.text = Text(Line.InspectMat);
            MarkBonusPocket();
            Page(m_Bet, BetPanelHeight, m_MatButton);
        }

        public void UpdateBet(BettingDividend? bet, int stake, int bonusPocket, int balance) =>
            UpdateBetControls(bet, stake, bonusPocket, balance, false,
                bet.HasValue && OrbitRouletteRules.CanSpin(bet.Value, stake, balance), Line.Spin);

        public void UpdateNetworkBet(BettingDividend? bet, int stake, int bonusPocket, int balance,
            bool locked, bool confirmed, bool canSpin)
        {
            bool canConfirm = !locked && bet.HasValue && OrbitRouletteRules.CanSpin(bet.Value, stake, balance);
            UpdateBetControls(bet, stake, bonusPocket, balance, locked, canConfirm || canSpin,
                canSpin ? Line.Spin : Line.ConfirmBet);
            if (locked) m_Hint.text = Text(confirmed ? Line.BetConfirmed : Line.ConfirmingBet);
        }

        void UpdateBetControls(BettingDividend? bet, int stake, int bonusPocket, int balance,
            bool locked, bool canUseSpinButton, Line spinLabel)
        {
            m_BetChoice = bet;
            m_BetLocked = locked;
            m_BalanceText.text = Caption(Line.Balance, balance);
            m_StakeText.text = Caption(Line.Bet, stake);
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            m_SpinButtonLabel.text = Text(spinLabel);
            m_SpinButton.interactable = canUseSpinButton;
            m_Minus.interactable = !locked && stake > OrbitRouletteRules.MinimumStake;
            m_Plus.interactable = !locked && stake < Mathf.Min(OrbitRouletteRules.MaximumStake, balance);
            if (m_Bet.gameObject.activeSelf)
            {
                m_MatInput.interactable = m_MatFocused && !locked;
                m_MatRaycaster.enabled = m_MatFocused && !locked;
            }
            if ((selected == m_Minus.gameObject && !m_Minus.interactable) ||
                (selected == m_Plus.gameObject && !m_Plus.interactable))
                Focus(canUseSpinButton ? m_SpinButton : m_MatButton);
            if (selected == m_SpinButton.gameObject && !canUseSpinButton && locked)
            {
                m_ReturnFocusToSpin = true;
                Focus(m_MatButton);
            }
            else if (canUseSpinButton && m_ReturnFocusToSpin)
            {
                m_ReturnFocusToSpin = false;
                if (selected == m_MatButton.gameObject && m_Bet.gameObject.activeInHierarchy)
                    Focus(m_SpinButton);
            }
            m_Hint.text = balance < OrbitRouletteRules.MinimumStake ? Text(Line.Minimum) :
                bet == null ? Text(Line.Choose) :
                BetName(bet.Value) + Gap + Text(OrbitRouletteRules.Covers(bet.Value, bonusPocket) ? Line.Eligible : Line.Ineligible);
            PlaceChip(bet, stake);
            RefreshBetNavigation();
        }

        public void ShowSpin(int pocket)
        {
            m_LiveTitle.text = Text(Line.Spinning);
            m_LiveDetail.text = PocketTitle(pocket);
            m_BonusMeter.transform.parent.gameObject.SetActive(false);
            m_SkipButton.gameObject.SetActive(false);
            Page(m_Live, 132, null);
        }

        public void ShowBonus(int pocket)
        {
            m_LiveTitle.text = Text(Line.Draw);
            m_LiveDetail.text = Text(Line.Pocket) + Gap + PocketLabel(pocket);
            m_BonusMeter.transform.parent.gameObject.SetActive(true);
            m_SkipButton.gameObject.SetActive(true);
            SetMeter(0);
            Page(m_Live, 215, m_SkipButton);
        }

        public void SetMeter(float value) => m_BonusMeter.rectTransform.anchorMax = new Vector2(value, 1);

        public void ShowResult(int pocket, int payout, int bonus, int net, int balance, bool capped, bool won,
            bool? networkOwnerCanAdvance = null)
        {
            bool refunded = pocket < 0;
            if (refunded) net = 0;
            m_ResultTitle.text = refunded ? Text(Line.Refunded) : Text(Line.Pocket) + Gap + PocketLabel(pocket);
            m_ResultDetail.text = refunded ? Text(Line.Unsettled) :
                Caption(Line.Payout, payout) + Environment.NewLine + Caption(Line.Extra, bonus);
            if (capped) m_ResultDetail.text += Environment.NewLine + Text(Line.BalanceCapped);
            m_ResultDetail.rectTransform.sizeDelta = new Vector2(396, capped ? 93 : 65);
            m_Net.rectTransform.anchoredPosition = new Vector2(22, capped ? -181 : -151);
            ((RectTransform)m_NextButton.transform).anchoredPosition = new Vector2(22, capped ? -253 : -223);
            ((RectTransform)m_ResultLeave.transform).anchoredPosition = new Vector2(275, capped ? -253 : -223);
            m_Net.text = Text(Line.Net) + Gap + net.ToString("+0;-0;0") + Environment.NewLine + Caption(Line.Balance, balance);
            m_ResultTitle.color = won ? OasHudTheme.Positive : OasHudTheme.Body;
            m_ResultDetail.color = won ? OasHudTheme.Positive : OasHudTheme.Body;
            m_Net.color = net > 0 ? OasHudTheme.Positive : net < 0 ? OasHudTheme.Negative : OasHudTheme.Body;
            m_NextButton.interactable = networkOwnerCanAdvance ?? balance >= OrbitRouletteRules.MinimumStake;
            Page(m_Result, capped ? 311 : 281, m_NextButton.interactable ? m_NextButton : m_ResultLeave);
            if (won)
            {
                m_ResultDetail.rectTransform.localScale = new Vector3(1f, 1.10f, 1f);
                m_ResultTween = m_ResultDetail.rectTransform.DOScaleY(1f, .34f)
                    .SetEase(Ease.OutCubic).SetUpdate(true).SetLink(gameObject);
            }
        }

        public void SetNextAvailable(bool available)
        {
            if (m_Result == null || !m_Result.gameObject.activeInHierarchy) return;
            m_NextButton.interactable = available;
            m_PageFocus = available ? m_NextButton : m_ResultLeave;
            if (!available && EventSystem.current != null &&
                EventSystem.current.currentSelectedGameObject == m_NextButton.gameObject)
                Focus(m_ResultLeave);
        }

        public bool TryBack()
        {
            if (m_Root == null || !m_Root.gameObject.activeSelf) return false;
            if (m_Odds.gameObject.activeSelf)
                BackToBet();
            else if (m_Bet.gameObject.activeSelf && m_MatFocused)
                ToggleMat();
            else
                return false;
            return true;
        }

        public void Close()
        {
            StopWatchingNavigation();
            if (m_Root == null) return;
            StopResultTween();
            Focus(null);
            SetMatVisible(false);
            m_MatCanvas.worldCamera = null;
            m_Root.gameObject.SetActive(false);
        }

        void Page(RectTransform page, float height, Button focus)
        {
            StopResultTween();
            bool betting = page == m_Bet;
            m_Bet.gameObject.SetActive(betting);
            m_Odds.gameObject.SetActive(page == m_Odds);
            m_Live.gameObject.SetActive(page == m_Live);
            m_Result.gameObject.SetActive(page == m_Result);
            m_Panel.anchorMin = m_Panel.anchorMax = betting ? new Vector2(.5f, 0f) : new Vector2(1f, .5f);
            m_Panel.pivot = betting ? new Vector2(.5f, 0f) : new Vector2(1f, .5f);
            m_Panel.anchoredPosition = betting ? new Vector2(0f, 14f) : new Vector2(-28f, 0f);
            m_Panel.sizeDelta = new Vector2(betting ? BetPanelWidth : 440, height);
            SetMatVisible(betting || page == m_Odds, betting && m_MatFocused);
            if (betting) RefreshBetNavigation();
            m_PageFocus = focus;
            Focus(focus);
        }

        void StopResultTween()
        {
            m_ResultTween?.Kill();
            m_ResultTween = null;
            m_ResultDetail.rectTransform.localScale = Vector3.one;
        }

        void WatchNavigation()
        {
            StopWatchingNavigation();
            if (EventSystem.current == null || EventSystem.current.currentInputModule is not InputSystemUIInputModule module)
                return;
            m_NavigateAction = module.move?.action;
            m_SubmitAction = module.submit?.action;
            if (m_NavigateAction != null) m_NavigateAction.performed += RecoverFocus;
            if (m_SubmitAction != null) m_SubmitAction.performed += RecoverFocusAfterSubmit;
        }

        void StopWatchingNavigation()
        {
            if (m_NavigateAction != null) m_NavigateAction.performed -= RecoverFocus;
            if (m_SubmitAction != null) m_SubmitAction.performed -= RecoverFocusAfterSubmit;
            m_NavigateAction = m_SubmitAction = null;
        }

        void RecoverFocus(InputAction.CallbackContext input)
        {
            m_ReturnFocusToSpin = false;
            Button target = GetRecoveryTarget(input);
            if (target != null) Focus(target);
        }

        void RecoverFocusAfterSubmit(InputAction.CallbackContext input)
        {
            Button target = GetRecoveryTarget(input);
            if (target != null) RestoreFocusAfterUiEvents(target).Forget();
        }

        async UniTaskVoid RestoreFocusAfterUiEvents(Button target)
        {
            // 入力を処理した後にフォーカスを戻し、同じ決定入力でベットが変わるのを防ぐ。
            bool cancelled = await UniTask.Yield(PlayerLoopTiming.LastPostLateUpdate, destroyCancellationToken)
                .SuppressCancellationThrow();
            if (!cancelled && CanRestoreFocus(target)) Focus(target);
        }

        Button GetRecoveryTarget(InputAction.CallbackContext input)
        {
            if (input.control.device is not (Gamepad or Joystick or Keyboard)) return null;
            Button target = m_MatFocused && !m_BetLocked && m_Bet.gameObject.activeInHierarchy ? BetFocus() : m_PageFocus;
            return CanRestoreFocus(target) ? target : null;
        }

        static bool CanRestoreFocus(Button target) =>
            target != null && target.isActiveAndEnabled && target.IsInteractable() &&
            EventSystem.current != null && EventSystem.current.currentSelectedGameObject == null;

        void OnDestroy()
        {
            StopWatchingNavigation();
            m_ResultTween?.Kill();
        }

        void Focus(Button button)
        {
            EventSystem system = EventSystem.current;
            if (system == null) return;
            if (button != null)
                system.SetSelectedGameObject(button.gameObject);
            else if (system.currentSelectedGameObject != null &&
                (system.currentSelectedGameObject.transform.IsChildOf(m_Root) ||
                 system.currentSelectedGameObject.transform.IsChildOf(Mat)))
                system.SetSelectedGameObject(null);
        }

        const string Gap = "  ";
        string Text(Line line) => (m_Lines ??= m_Japanese.text.Split('\n'))[(int)line].TrimEnd();
        string Caption(Line line, int value) => Text(line) + Gap + value;
        string PocketTitle(int pocket) => Text(Line.BonusNumber) + Gap + PocketLabel(pocket);
        string PocketLabel(int pocket) => pocket + Gap + Text(pocket == 0 ? Line.Green :
            OrbitRouletteRules.Covers(BettingDividend.Red, pocket) ? Line.Red : Line.Black);
        string BetName(BettingDividend bet) => bet == BettingDividend.Red ? Text(Line.Red) :
            bet == BettingDividend.Black ? Text(Line.Black) : PocketLabel((int)bet);
    }
}
