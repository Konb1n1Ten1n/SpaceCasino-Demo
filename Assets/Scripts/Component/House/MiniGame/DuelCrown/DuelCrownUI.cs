using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using SpaceCasino.UI;
using TextImport;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace SpaceCasino.House
{
    /// <summary>筐体の共通画面へ、中世のカード決闘を描く。操作はすべてUGUIイベント経由。</summary>
    public sealed class DuelCrownUI : MonoBehaviour
    {
        private DuelCrownGame m_Game;
        private HouseMiniGameScreenCanvas m_Screen;
        private RectTransform m_Body;
        private CanvasGroup m_BodyGroup;
        private readonly List<Button> m_Buttons = new();
        private readonly List<RawImage> m_BackgroundLayers = new();
        private HouseMiniGameAudio m_Audio;
        private DuelCrownSoundCues m_SoundCues = new();
        private int m_RenderGeneration;
        private bool m_Rules;
        private int m_Selected = -1;
        private int m_SelectedRevision = -1;
        private int m_AnimatedRevision = -1;
        public LocalizationLanguage Language => m_Screen.Language;

        // 筐体内の絵柄は、紙札・赤い封印・暗い対戦布の組合せで統一する。
        private static Color Gold => new(.79f, .62f, .32f, 1f);
        private static Color Ink => new(.16f, .12f, .10f, 1f);
        private static Color Paper => new(.88f, .84f, .73f, 1f);
        private static Color Seal => new(.46f, .16f, .17f, 1f);
        private static Color Board => new(.08f, .13f, .12f, 1f);
        private static Color TextColor => new(.91f, .88f, .79f, 1f);
        private static Color Muted => new(.64f, .62f, .54f, 1f);
        private static Color Opponent => new(.82f, .45f, .39f, 1f);
        private static Color Player => new(.51f, .72f, .63f, 1f);

        private void OnEnable() { if (Application.isPlaying) InputSystem.onActionChange += HandleInputActionChange; }
        private void OnDisable() => InputSystem.onActionChange -= HandleInputActionChange;

        private void HandleInputActionChange(object value, InputActionChange change)
        {
            if (change != InputActionChange.ActionPerformed || value is not InputAction action
                || (action.activeControl?.device is not Gamepad && action.activeControl?.device is not Joystick)
                || m_Body == null || m_BodyGroup == null || !m_BodyGroup.interactable
                || m_Screen == null || !m_Screen.Group.interactable || EventSystem.current == null) return;
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            if (selected != null && selected.transform.IsChildOf(m_Body)) return;
            // マウスで開いたあとにゲームパッドへ切り替えても、現在の画面から操作を始められるようにする。
            FocusAsync(m_RenderGeneration, null).Forget();
        }

        public static DuelCrownUI Create(DuelCrownGame game)
        {
            HouseMiniGameScreenCanvas screen = HouseMiniGameScreenCanvas.Create("DuelCrownUI", game.ScreenSurface, 690);
            var view = screen.gameObject.AddComponent<DuelCrownUI>();
            view.m_Game = game;
            view.m_Screen = screen;
            view.m_Audio = screen.gameObject.AddComponent<HouseMiniGameAudio>();
            try
            {
                view.BuildBackground();
                Image dim = RetroUiFactory.CreateImage(screen.Content, "Dim",
                    new Color(.055f, .045f, .04f, view.m_BackgroundLayers.Count > 0 ? .82f : .97f), true);
                RetroUiFactory.Stretch(dim.rectTransform);
                view.RenderTitle();
                screen.Finish();
                if (view.m_BackgroundLayers.Count > 0) view.ScrollBackgroundAsync().Forget();
                return view;
            }
            catch { screen.Dispose(); throw; }
        }

        public void Dispose() { if (this != null) m_Screen.Dispose(); }

#if UNITY_EDITOR
        /// <summary>描画部品とサンプルだけを使用し、進行・音声・通信は起動しない。</summary>
        public static DuelCrownUI CreateEditorPreview(Transform parent, LocalizationLanguage language,
            TMP_FontAsset font, int page, DuelCrownState state)
        {
            var screen = HouseMiniGameScreenCanvas.CreateEditorPreview(parent, language, font);
            var view = screen.gameObject.AddComponent<DuelCrownUI>();
            view.m_Screen = screen;
            var dim = RetroUiFactory.CreateImage(screen.Content, "Dim", OasHudTheme.For(screen.Content).Panel, true);
            RetroUiFactory.Stretch(dim.rectTransform);
            if (page == 0) view.RenderTitle();
            else if (page == 1) view.ShowRules();
            else if (page == 2) view.RenderConnectionFailure();
            else view.Render(state);
            return view;
        }
#endif

        private void BuildBackground()
        {
            Texture2D[] textures = m_Game.BackgroundLayers;
            if (textures == null) return;
            var root = new GameObject("Background", typeof(RectTransform));
            root.transform.SetParent(m_Screen.Content, false);
            RetroUiFactory.Stretch((RectTransform)root.transform);
            foreach (Texture2D texture in textures)
            {
                if (texture == null) continue;
                var go = new GameObject("Layer" + m_BackgroundLayers.Count, typeof(RectTransform));
                go.transform.SetParent(root.transform, false);
                var layer = go.AddComponent<RawImage>();
                RetroUiFactory.Stretch(layer.rectTransform);
                layer.texture = texture;
                layer.raycastTarget = false;
                // 原画の縦横比を保って筐体を埋める。上下だけを中央から切り取る。
                float height = Mathf.Min(1f, (float)texture.width / texture.height * 1080f / 1920f);
                layer.uvRect = new Rect(0, (1f - height) * .5f, 1, height);
                m_BackgroundLayers.Add(layer);
            }
        }

        private async UniTaskVoid ScrollBackgroundAsync()
        {
            var token = this.GetCancellationTokenOnDestroy();
            while (true)
            {
                if (await UniTask.Yield(PlayerLoopTiming.Update, token).SuppressCancellationThrow() || this == null) return;
                if (!isActiveAndEnabled || m_Screen.Group.alpha <= 0f) continue;
                float dt = Mathf.Min(Time.deltaTime, .1f);
                for (int i = 0; i < m_BackgroundLayers.Count; i++)
                {
                    RawImage layer = m_BackgroundLayers[i];
                    Rect uv = layer.uvRect;
                    // 決闘中は街を歩いているように見せず、遠景だけが緩やかに移る程度にする。
                    uv.x = Mathf.Repeat(uv.x + dt * Mathf.Lerp(.00035f, .0015f,
                        (float)i / Mathf.Max(1, m_BackgroundLayers.Count - 1)), 1f);
                    layer.uvRect = uv;
                }
            }
        }

        public void SetInteractable(bool value)
        {
            m_Screen.SetInteractable(value);
            if (value) FocusAsync(m_RenderGeneration, null).Forget();
        }
        public void SetPending(bool value) { if (m_BodyGroup != null) m_BodyGroup.interactable = !value; }

        private string L(string jp, string en, string cn, string ru, string ko)
            => DuelCrownText.Pick(Language, jp, en, cn, ru, ko);

        private void Begin(bool battle = false)
        {
            m_RenderGeneration++;
            if (m_Body != null)
            {
                // 選択中のボタンを破棄する前に、EventSystemから参照を外す。
                GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                if (selected != null && selected.transform.IsChildOf(m_Body))
                    EventSystem.current.SetSelectedGameObject(null);
                m_Body.gameObject.SetActive(false);
                if (Application.isPlaying) Destroy(m_Body.gameObject);
                else DestroyImmediate(m_Body.gameObject);
            }
            m_Buttons.Clear();
            var go = new GameObject("View", typeof(RectTransform), typeof(CanvasGroup));
            go.transform.SetParent(m_Screen.Content, false);
            m_Body = (RectTransform)go.transform;
            RetroUiFactory.Stretch(m_Body);
            go.TryGetComponent(out m_BodyGroup);
            Emblem(m_Body, 10, 64, 39, 64, Gold);
            Text("Brand", "DUELCROWN", battle ? 42 : 58, 148, 25, 1080, 86, TextColor);
            Text("Tagline", battle
                ? L("五点先取の決闘", "FIRST TO FIVE", "五分先取决斗", "ДУЭЛЬ ДО ПЯТИ ОЧКОВ", "5점 선취 결투")
                : L("王冠をめぐる、十一枚の駆け引き。", "Eleven cards. One crown.", "十一张牌，一顶王冠。", "Одиннадцать карт. Одна корона.", "열한 장의 카드, 하나의 왕관."),
                23, 151, 99, 1220, 44, Muted);
            Image("RuleLine", new Color(Gold.r, Gold.g, Gold.b, .4f), 64, 145, 1792, 2);
            Text("Vendor", HouseMiniGameText.VENDOR, 18, 1070, 1041, 786, 30, Muted, TextAlignmentOptions.Right);
            Text("EscapeHint", L("ESC  筐体のゲーム一覧へ", "ESC  Cabinet games", "ESC  返回游戏列表", "ESC  Игры автомата", "ESC  게임 목록"),
                21, 64, 1036, 900, 38, Muted);
        }

        private void End(string previous = null)
        {
            m_Screen.ApplyLayer();
            OasGameUiStyle.Apply(m_Body, m_Screen.Font);
            // 全方向の移動はUGUIのナビゲーションに任せる。再描画前の選択は名前で戻す。
            if (Application.isPlaying) FocusAsync(m_RenderGeneration, previous).Forget();
        }

        public void RenderTitle()
        {
            m_SoundCues = new DuelCrownSoundCues();
            if (m_Audio != null) m_Audio.Cancel();
            m_Rules = false;
            Begin();
            // 実際に使うカードを入口にも並べ、ゲームの内容を絵で伝える。
            Card("TitleSlave", 1, 1, 1205, 410, 200, 320, false, null, false, false, showEffect: false);
            Card("TitleKing", 10, 10, 1415, 265, 220, 400, false, null, false, false, showEffect: false);
            Card("TitleQueen", 11, 11, 1645, 455, 200, 320, false, null, false, false, showEffect: false);
            Text("Intro", L("手札は3枚。同時に1枚を出し、先に5点をつかむ。\n数値を覆す役職の力で、王国の勝者となれ。",
                "Three cards in hand. Reveal one together. First to five wins.\nTurn the tables with the powers of the court.",
                "手持三张牌，同时出牌，先得5分者获胜。\n善用角色能力，成为王国的赢家。",
                "Три карты в руке. Ходите одновременно. Цель — 5 очков.\nИспользуйте силу придворных, чтобы победить.",
                "손패는 3장. 동시에 한 장씩 내고 먼저 5점을 얻으세요.\n역할의 힘으로 왕국의 승자가 되세요."),
                30, 100, 223, 1110, 154, TextColor);
            Button("Cpu", L("CPUと決闘", "Duel the CPU", "与电脑决斗", "Дуэль с ИИ", "CPU와 결투"), 100, 425, 840, 90, () => m_Game?.StartCpu(), primary: true);
            Button("Online", L("同じホストのプレイヤーと決闘", "Duel players on this host", "与同一主机的玩家决斗", "Дуэль с игроками этого хоста", "같은 호스트의 플레이어와 결투"),
                100, 540, 840, 90, () => m_Game?.EnterOnline(), m_Game != null && m_Game.CanPlayOnline);
            Text("NetworkHint", L("対人戦は同じホストに接続した2人が、同じ筐体から参加します。",
                "Two players connected to the same host join at the same cabinet.",
                "两位玩家须连接同一主机，并从同一台机器加入。",
                "Два игрока у одного хоста вступают в игру на одном автомате.",
                "같은 호스트에 연결된 두 플레이어가 같은 기기에서 참가합니다."),
                23, 100, 653, 1080, 96, Muted);
            Button("Rules", RulesLabel(), 100, 802, 400, 76, ShowRules);
            Button("Cabinet", L("ゲーム一覧", "Cabinet games", "游戏列表", "Игры автомата", "게임 목록"), 540, 802, 400, 76,
                () => HouseMiniGameHost.ReturnToMenu());
            End();
        }

        public void RenderMessage(string message)
        {
            Begin();
            Text("Message", message, 36, 160, 330, 1580, 180, TextColor, TextAlignmentOptions.Center);
            Button("Back", BackLabel(), 650, 740, 620, 76, () => m_Game?.ShowTitle());
            End();
        }

        public void RenderConnectionFailure()
        {
            Begin();
            Text("Failure", L("ホストから応答がありません。再取得するか、決闘の入口へ戻れます。",
                "No response from the host. Retry or return to the duel menu.", "主机没有响应。请重试或返回决斗菜单。",
                "Хост не отвечает. Повторите запрос или вернитесь в меню.", "호스트의 응답이 없습니다. 다시 시도하거나 결투 메뉴로 돌아가세요."),
                32, 160, 330, 1580, 180, TextColor, TextAlignmentOptions.Center);
            Button("Retry", L("再取得", "Retry", "重试", "Повторить", "다시 시도"), 370, 620, 540, 80, () => m_Game?.RequestRefresh());
            Button("Back", BackLabel(), 970, 620, 540, 80, () => m_Game?.ShowTitle());
            End();
        }

        public void Render(DuelCrownState state)
        {
            if (m_Audio != null) m_Audio.PlaySequence(m_SoundCues.Advance(state));
            if (m_Rules) { ShowRules(); return; }
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            string focus = selected != null ? selected.name : null;
            if (m_SelectedRevision != state.Revision) { m_Selected = -1; m_SelectedRevision = state.Revision; }
            Begin(state.Phase != DuelCrownPhase.Lobby);
            if (state.Phase == DuelCrownPhase.Lobby) RenderLobby(state);
            else RenderBattle(state);
            End(focus);
        }

        private void RenderLobby(DuelCrownState s)
        {
            Text("LobbyTitle", L("決闘の準備", "Prepare for the duel", "准备决斗", "Подготовка к дуэли", "결투 준비"), 40, 100, 205, 1560, 70, Gold);
            for (int p = 0; p < 2; p++)
            {
                float x = 100 + p * 890;
                Panel("Seat" + p, x, 320, 800, 218);
                Image("SeatStripe" + p, p == 0 ? Player : Opponent, x, 320, 6, 218);
                Text("Player" + p, s.Present[p] ? s.Names[p] : WaitingLabel(), 36, x + 32, 350, 736, 66, TextColor);
                Text("Ready" + p, s.Ready[p] ? L("準備完了", "Ready", "已就绪", "Готов", "준비 완료") : WaitingLabel(),
                    28, x + 32, 442, 736, 50, s.Ready[p] ? Player : Muted);
            }
            Text("Rule", DuelCrownText.Rule(s.OpenHands, Language), 32, 100, 575, 760, 60, Gold);
            bool canChange = s.Viewer >= 0 && s.Viewer == (s.Present[0] ? 0 : 1);
            Button("ChangeRule", L("公開 / 非公開を切り替え", "Toggle open / hidden", "切换公开 / 隐藏", "Открытые / закрытые", "공개 / 비공개 전환"),
                990, 571, 800, 76, () => m_Game.RequestAction(DuelCrownAction.ToggleOpen), canChange);
            Text("LobbyHint", L("2人が準備を完了すると開始します。ルール変更時は準備を取り消します。",
                "The duel begins when both are ready. Changing rules clears readiness.",
                "双方就绪后开始。更改规则会取消就绪状态。", "Игра начнётся, когда оба готовы. Смена правил отменяет готовность.",
                "두 명 모두 준비되면 시작합니다. 규칙 변경 시 준비가 취소됩니다."), 25, 100, 682, 1660, 88, TextColor);
            if (s.Viewer >= 0)
                Button("Ready", L("準備完了", "Ready", "准备完成", "Готов", "준비 완료"), 100, 815, 800, 88,
                    () => m_Game.RequestAction(DuelCrownAction.Ready), !s.Ready[s.Viewer], primary: true);
            else Button("Join", L("対戦に参加", "Join duel", "加入对战", "Вступить", "대전 참가"), 100, 815, 800, 88,
                () => m_Game?.RequestJoin(), !s.Present[0] || !s.Present[1], primary: true);
            Button("Rules", RulesLabel(), 990, 815, 380, 88, ShowRules);
            Button("Back", BackLabel(), 1410, 815, 380, 88, () => m_Game?.ShowTitle());
        }

        private void RenderBattle(DuelCrownState s)
        {
            int me = s.Viewer >= 0 ? s.Viewer : 0;
            int op = 1 - me;
            Image("DuelCloth", Board, 532, 170, 798, 834);
            Image("OpponentEdge", Opponent, 548, 173, 764, 3);
            Image("PlayerEdge", Player, 548, 997, 764, 3);
            Text("Round", $"{L("第", "ROUND", "回合", "ХОД", "턴")} {s.Round} / 11", 29, 1430, 45, 420, 60, Gold, TextAlignmentOptions.Right);
            Score(s, op, 192, Opponent);
            Score(s, me, 335, Player);
            Text("Rule", DuelCrownText.Rule(s.OpenHands, Language), 24, 64, 492, 432, 46, Gold);
            Text("Status", Status(s), 26, 64, 550, 432, 158, TextColor);

            for (int h = 0; h < 3; h++)
            {
                int index = h;
                Card("OpponentCard" + h, s.Hands[op * 3 + h], s.Powers[op * 3 + h],
                    560 + h * 252, 184, 226, 250, false, null, s.Forced[op] == h, false);
                bool selectable = s.Viewer >= 0 && s.Phase == DuelCrownPhase.Selecting && !s.Ready[me]
                    && s.Hands[me * 3 + h] > 0 && (s.Forced[me] < 0 || s.Forced[me] == h);
                Card("Hand" + h, s.Hands[me * 3 + h], s.Powers[me * 3 + h],
                    560 + h * 252, 648, 226, 337, selectable,
                    () => { m_Selected = index; Render(m_Game.State); }, s.Forced[me] == h, m_Selected == h);
            }
            bool showResult = s.LastCards[0] > 0;
            if (showResult)
            {
                RectTransform left = Card("PlayedOpponent", s.LastCards[op], s.LastPowers[op], 715, 458, 144, 164, false, null, false, false);
                RectTransform right = Card("PlayedSelf", s.LastCards[me], s.LastPowers[me], 995, 458, 144, 164, false, null, false, false);
                Text("Versus", "VS", 36, 867, 508, 120, 64, Gold, TextAlignmentOptions.Center);
                if (Application.isPlaying && m_AnimatedRevision != s.Revision && (s.Phase == DuelCrownPhase.Reveal || s.Phase == DuelCrownPhase.Result))
                {
                    m_AnimatedRevision = s.Revision;
                    left.localScale = right.localScale = Vector3.one * .82f;
                    left.DOScale(1f, .18f).SetEase(Ease.OutQuad).SetLink(left.gameObject);
                    right.DOScale(1f, .18f).SetEase(Ease.OutQuad).SetLink(right.gameObject);
                }
            }
            else Text("Arena", L("カードを選び、場に出してください。", "Choose a card, then play it.", "请选择一张牌，然后出牌。",
                "Выберите карту и сыграйте её.", "카드를 고른 뒤 내세요."), 29, 560, 475, 730, 112, TextColor, TextAlignmentOptions.Center);

            Text("ArchiveTitle", L("使われたカード", "Played cards", "已用卡牌", "Сыгранные карты", "사용한 카드"), 30, 1388, 191, 460, 58, Gold);
            Text("ArchiveOpponent", s.Names[op], 23, 1388, 253, 450, 38, Opponent);
            Discards(s.Discards[op], 299, Opponent);
            Text("ArchiveSelf", s.Names[me], 23, 1388, 414, 450, 38, Player);
            Discards(s.Discards[me], 460, Player);
            if (m_Selected >= 0)
            {
                int card = s.Hands[me * 3 + m_Selected];
                Text("SelectedEffect", DuelCrownText.CardName(card, Language) + "\n" + DuelCrownText.Effect(card, Language),
                    27, 1388, 610, 450, 245, TextColor);
            }
            else Text("EffectHint", L("カードの説明は手札に表示されます。詳しい優先順位は「遊び方」へ。",
                "Effects appear on your cards. See How to play for priority rules.", "手牌上会显示效果。优先顺序请查看玩法。",
                "Эффекты указаны на картах. Порядок действия описан в правилах.", "카드에 효과가 표시됩니다. 우선순위는 플레이 방법에서 확인하세요."),
                26, 1388, 610, 450, 200, Muted);

            if (s.Phase == DuelCrownPhase.Selecting && s.Viewer >= 0)
                Button("Play", L("選んだカードを出す", "Play selected card", "打出所选卡牌", "Сыграть карту", "선택한 카드 내기"), 64, 731, 432, 76,
                    () => m_Game.RequestAction(DuelCrownAction.Play, m_Selected), m_Selected >= 0 && !s.Ready[me], primary: true);
            else if (s.Phase == DuelCrownPhase.Reveal && s.Viewer >= 0)
                Button("Continue", L("次へ", "Continue", "继续", "Далее", "계속"), 64, 731, 432, 76,
                    () => m_Game.RequestAction(DuelCrownAction.Continue), !s.Ready[me], primary: true);
            else if (s.Phase == DuelCrownPhase.Result && s.Viewer >= 0)
                Button("Rematch", L("再戦の準備へ", "Prepare rematch", "准备再战", "К реваншу", "재대전 준비"), 64, 731, 432, 76,
                    () => m_Game.RequestAction(DuelCrownAction.Rematch), primary: true);

            Button("Rules", RulesLabel(), 64, 839, 432, 64, ShowRules);
            Button("Back", BackLabel(), 64, 923, 432, 64, () => m_Game?.ShowTitle());
            if (s.Phase == DuelCrownPhase.Options && s.OptionKind != 0) RenderOptions(s);
        }

        private void Score(DuelCrownState s, int p, float y, Color color)
        {
            Text("Name" + p, s.Names[p], 31, 64, y, 432, 59, color);
            for (int i = 0; i < 5; i++)
            {
                Image point = Image("Point" + p + i, i < s.Scores[p] ? color : Ink, 70 + i * 80, y + 66, 54, 27);
                RetroUiFactory.AddFrame(point.rectTransform, 1, i < s.Scores[p] ? color : Muted);
            }
            Text("Deck" + p, $"{s.Scores[p]} / 5     {L("山札", "Deck", "牌堆", "Колода", "덱")} {s.DeckCounts[p]}",
                23, 64, y + 101, 432, 38, Muted);
        }

        private void Discards(int mask, float y, Color color)
        {
            for (int i = 1; i <= 11; i++)
            {
                int col = (i - 1) % 6, row = (i - 1) / 6;
                bool used = (mask & (1 << i)) != 0;
                string symbol = i == 10 ? "K" : i == 11 ? "Q" : i.ToString();
                Text("Used" + y + i, symbol, 27, 1390 + col * 74, y + row * 52, 61, 46,
                    used ? color : new Color(Muted.r, Muted.g, Muted.b, .4f), TextAlignmentOptions.Center);
                if (used) Image("UsedMark" + y + i, color, 1407 + col * 74, y + row * 52 + 40, 27, 2);
            }
        }

        private string Status(DuelCrownState s)
        {
            if (s.Phase == DuelCrownPhase.Result)
            {
                string result = s.Winner < 0 ? L("決闘は引き分け", "Duel drawn", "决斗平局", "Дуэль: ничья", "결투 무승부")
                    : s.Names[s.Winner] + "\n" + L("勝利", "VICTORY", "胜利", "ПОБЕДА", "승리");
                return result + (s.Forfeit ? "\n" + L("相手が退出しました。", "Opponent left.", "对手已退出。", "Противник вышел.", "상대가 나갔습니다.") : "");
            }
            if (s.Phase == DuelCrownPhase.Reveal)
                return (s.RoundWinner < 0 ? L("引き分け", "Draw", "平局", "Ничья", "무승부") : s.Names[s.RoundWinner] + "\n" + L("この手番の勝者", "Wins this round", "赢得本回合", "Выигрывает этот ход", "이번 턴 승리"));
            if (s.Viewer < 0) return L("対戦中です。再戦の準備画面で空席に参加できます。", "Duel in progress. Join an empty seat in the next lobby.",
                "对战进行中。请在再战准备界面加入空位。", "Дуэль идёт. Займите свободное место в следующем лобби.", "대전 중입니다. 다음 준비 화면에서 빈자리에 참가할 수 있습니다.");
            if (s.Ready[s.Viewer]) return WaitingLabel();
            if (s.Phase == DuelCrownPhase.Options) return L("カード効果を選択してください。", "Choose the card effect.", "请选择卡牌效果。", "Выберите действие эффекта.", "카드 효과를 선택하세요.");
            if (s.Forced[s.Viewer] >= 0) return L("教皇に指定されています。光るカードを出してください。", "The Pope chose your card. Play the marked card.",
                "教皇已指定卡牌，请打出标记的牌。", "Папа назначил вашу карту. Сыграйте отмеченную.", "교황이 카드를 지정했습니다. 표시된 카드를 내세요.");
            return L("手札から1枚を選んでください。", "Select one card from your hand.", "请从手牌中选择一张。", "Выберите карту из руки.", "손패에서 한 장을 고르세요.");
        }

        private void RenderOptions(DuelCrownState s)
        {
            Image("OptionDim", Board, 510, 159, 1335, 849);
            Text("OptionTitle", s.OptionKind == 1
                ? L("貴族：山札から1枚選ぶ", "Noble: choose a draw", "贵族：选择一张牌", "Вельможа: выберите карту", "귀족: 뽑을 카드 선택")
                : L("教皇：相手の次のカードを指定", "Pope: choose the enemy's next card", "教皇：指定对手下一张牌", "Папа: назначьте карту противника", "교황: 상대의 다음 카드 지정"),
                33, 551, 190, 1220, 70, Gold);
            for (int i = 0; i < s.ChoiceCards.Length; i++)
            {
                int target = s.ChoiceIndexes[i];
                float x = 552 + i % 4 * 309, y = 283 + i / 4 * 343;
                Card("Choice" + target, s.ChoiceCards[i], s.ChoiceCards[i], x, y, 280, 313, true,
                    () => m_Game.RequestAction(DuelCrownAction.Choose, target), false, false);
            }
        }

        private RectTransform Card(string name, int card, int power, float x, float y, float w, float h,
            bool clickable, UnityEngine.Events.UnityAction onClick, bool forced, bool selected, bool showEffect = true)
        {
            bool hidden = card < 0;
            Color cardColor = hidden ? Seal : selected ? new Color(.96f, .87f, .63f, 1) : Paper;
            Image("Shadow" + name, new Color(0, 0, 0, .3f), x + 5, y + 7, w, h);
            Image face = Image(name, cardColor, x, y, w, h);
            RectTransform rect = face.rectTransform;
            rect.gameObject.AddComponent<OasPreserveArtwork>();
            RetroUiFactory.AddFrame(rect, forced || selected ? 5f : 2f, forced ? Opponent : selected ? Gold : Ink);
            if (card == 0) { face.color = Board; return rect; }
            // 裏面は織り目と王冠、表面は余白とインクで区別する。
            if (hidden)
            {
                for (int i = 1; i <= 5; i++)
                {
                    Image stitch = RetroUiFactory.CreateImage(rect, "Weave" + i, new Color(Paper.r, Paper.g, Paper.b, .12f));
                    Place(stitch.rectTransform, 12, i * h / 6, w - 24, 2);
                }
            }
            Emblem(rect, card, w * .5f - h * .19f, h * .16f, h * .38f, hidden ? Paper : Seal);
            if (card > 0)
            {
                string rank = card == 10 ? "K" : card == 11 ? "Q" : power.ToString();
                ChildText(rect, "Rank", rank, h < 200 ? 28 : 35, 12, 8, w - 24, 54, Ink);
                if (h >= 200)
                {
                    ChildText(rect, "Name", DuelCrownText.CardName(card, Language), 27, 10, h * .54f, w - 20, 51, Ink, TextAlignmentOptions.Center);
                    if (h >= 300 && showEffect) ChildText(rect, "Effect", DuelCrownText.Effect(card, Language), 22, 17, h * .73f - 13, w - 34, h * .27f + 5, Ink);
                }
                if (forced) ChildText(rect, "Forced", L("指定", "FORCED", "指定", "ЗАДАНА", "지정"), 19, 57, 14, w - 68, 32, Seal, TextAlignmentOptions.Right);
            }
            else if (h >= 200) ChildText(rect, "BackLabel", "DUELCROWN", 22, 10, h * .62f, w - 20, 50, Paper, TextAlignmentOptions.Center);
            if (clickable)
            {
                Button button = rect.gameObject.AddComponent<Button>();
                button.targetGraphic = face;
                button.onClick.AddListener(() => { HouseMiniGameAudio.Click(); onClick?.Invoke(); });
                ColorBlock colors = button.colors;
                colors.highlightedColor = new Color(1.13f, 1.13f, 1.13f, 1);
                colors.selectedColor = colors.highlightedColor;
                colors.pressedColor = new Color(.9f, .85f, .75f, 1);
                button.colors = colors;
                m_Buttons.Add(button);
            }
            return rect;
        }

        private void ShowRules()
        {
            m_Rules = true;
            Begin();
            Text("RulesIntro", L("各自11枚、手札3枚。同時に出して数値の大きい側が1点。先に5点、または11手終了時の得点で勝敗を決定。\n特殊勝利は数値より優先（奴隷 → 女王 → 国王 → 平民）。補正後に魔女で交換。得点は0～5。",
                "11 cards each, 3 in hand. Reveal together; higher power scores 1. First to 5 wins, or compare scores after 11 rounds.\nSpecial priority: Slave > Queen > King > Commoner. Witch swaps powers after bonuses. Points stay between 0 and 5.",
                "各11张牌，手持3张。同时出牌，数值大者得1分。先得5分获胜，或11回合后比较分数。\n特殊优先顺序：奴隶 > 女王 > 国王 > 平民。女巫交换加成后数值。分数范围0至5。",
                "У каждого 11 карт, в руке 3. Ходите одновременно; большая сила приносит 1 очко. Цель — 5 очков или лидерство после 11 ходов.\nПриоритет: раб > королева > король > простолюдин. Ведьма меняет силу после бонусов. Очки: от 0 до 5.",
                "각자 11장, 손패 3장. 동시에 내고 수치가 높으면 1점. 먼저 5점 또는 11턴 종료 시 점수로 승패를 정합니다.\n특수 승리 우선순위: 노예 > 여왕 > 국왕 > 평민. 보정 후 마녀가 수치를 교환합니다. 점수는 0~5."),
                25, 72, 167, 1776, 137, TextColor);
            for (int i = 1; i <= 11; i++)
            {
                float x = 72 + (i - 1) % 3 * 603, y = 324 + (i - 1) / 3 * 153;
                string rank = i == 10 ? "K" : i == 11 ? "Q" : i.ToString();
                Emblem(m_Body, i, x, y - 2, 48, Gold);
                Text("RuleName" + i, rank + "  " + DuelCrownText.CardName(i, Language), 28, x + 62, y, 498, 46, Gold);
                Text("RuleEffect" + i, DuelCrownText.Effect(i, Language), 23, x, y + 48, 552, 97, TextColor);
            }
            Button("CloseRules", L("閉じる", "Close", "关闭", "Закрыть", "닫기"), 1280, 897, 568, 85, () =>
            {
                m_Rules = false;
                if (m_Game.HasState) Render(m_Game.State); else RenderTitle();
            });
            End();
        }

        private string RulesLabel() => L("遊び方・カード一覧", "How to play / cards", "玩法 / 卡牌", "Правила / карты", "플레이 방법 / 카드");
        private string BackLabel() => L("決闘の入口へ戻る", "Back to duel menu", "返回决斗菜单", "В меню дуэли", "결투 메뉴로 돌아가기");
        private string WaitingLabel() => L("相手を待っています", "Waiting for opponent", "等待对手", "Ожидание противника", "상대를 기다리는 중");

        private Button Button(string name, string label, float x, float y, float w, float h, UnityEngine.Events.UnityAction click, bool enabled = true, bool primary = false)
        {
            Button b = RetroUiFactory.CreateButton(m_Body, name, label, 28, m_Screen.Font, () =>
            {
                HouseMiniGameAudio.Click(name == "Play" ? SeType.PlayCardCardMove : SeType.ArcadeSelect);
                click?.Invoke();
            });
            Place((RectTransform)b.transform, x, y, w, h);
            RetroUiFactory.RestyleButton(b, primary ? Gold : Ink, Paper, new Color(.21f, .2f, .17f, 1),
                primary ? Ink : TextColor, Ink, Muted, primary ? Gold : new Color(Gold.r, Gold.g, Gold.b, .32f));
            foreach (TMP_Text text in b.GetComponentsInChildren<TMP_Text>(true))
            {
                text.enableAutoSizing = true;
                text.fontSizeMin = 20;
                text.fontSizeMax = 28;
                text.margin = new Vector4(12, 4, 12, 4);
            }
            b.interactable = enabled;
            if (b.TryGetComponent<SaveSlotRowView>(out var view)) view.Refresh();
            if (enabled) m_Buttons.Add(b);
            return b;
        }

        private TMP_Text Text(string name, string value, float size, float x, float y, float w, float h, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft) => ChildText(m_Body, name, value, size, x, y, w, h, color, align);

        private TMP_Text ChildText(Transform parent, string name, string value, float size, float x, float y, float w, float h, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft)
        {
            TMP_Text t = RetroUiFactory.CreateText(parent, name, value, size, align, m_Screen.Font);
            t.color = color;
            t.richText = false;
            t.enableAutoSizing = true;
            t.fontSizeMin = size * .72f;
            t.fontSizeMax = size;
            t.textWrappingMode = TextWrappingModes.Normal;
            t.overflowMode = TextOverflowModes.Truncate;
            Place(t.rectTransform, x, y, w, h);
            return t;
        }

        private Image Image(string name, Color color, float x, float y, float w, float h)
        {
            Image image = RetroUiFactory.CreateImage(m_Body, name, color, true);
            Place(image.rectTransform, x, y, w, h);
            return image;
        }

        private void Panel(string name, float x, float y, float w, float h)
        {
            Image image = Image(name, Ink, x, y, w, h);
            RetroUiFactory.AddFrame(image.rectTransform, 1, new Color(Gold.r, Gold.g, Gold.b, .3f));
        }

        private static void Emblem(Transform parent, int card, float x, float y, float size, Color color)
        {
            var go = new GameObject("Emblem", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var graphic = go.AddComponent<DuelCrownEmblem>();
            graphic.Card = card;
            graphic.color = color;
            graphic.raycastTarget = false;
            Place((RectTransform)go.transform, x, y, size, size);
        }

        private static void Place(RectTransform r, float x, float y, float w, float h)
        {
            r.anchorMin = r.anchorMax = new Vector2(0, 1);
            r.pivot = new Vector2(0, 1);
            r.anchoredPosition = new Vector2(x, -y);
            r.sizeDelta = new Vector2(w, h);
        }

        private async UniTaskVoid FocusAsync(int generation, string previous)
        {
            if (await UniTask.Yield(PlayerLoopTiming.Update, this.GetCancellationTokenOnDestroy()).SuppressCancellationThrow()) return;
            if (this == null || generation != m_RenderGeneration || EventSystem.current == null || m_Buttons.Count == 0) return;
            UIcanvasCtrl ui = FindFirstObjectByType<UIcanvasCtrl>();
            if (ui == null || !ui.IsGamepadActive) return;
            GameObject selected = EventSystem.current.currentSelectedGameObject;
            // 入力機器切替の補完処理は、同じフレームに復元された選択を上書きしない。
            if (previous == null && selected != null && selected.transform.IsChildOf(m_Body)) return;
            Button target = m_Buttons.Find(b => b != null && b.name == previous) ?? m_Buttons[0];
            EventSystem.current.SetSelectedGameObject(target.gameObject);
        }
    }
}
