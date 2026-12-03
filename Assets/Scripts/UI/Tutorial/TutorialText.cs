using TextImport;

namespace SpaceCasino.UI
{
    public static class TutorialText
    {
        static string Pick(LocalizationLanguage language, params string[] values) => values[UnityEngine.Mathf.Clamp((int)language, 0, values.Length - 1)];
        public static string Objective(TutorialQuestId id, LocalizationLanguage language)
        {
            var text = id switch
            {
                TutorialQuestId.Move => new[] { "あなたの星へようこそ。\nドローンで少し移動して、星に置きたいものを探しましょう。", "Welcome to your planet.\nMove your drone and find a place you would like to build.", "欢迎来到你的星球。\n移动无人机，找一处想布置的地方。", "Добро пожаловать на вашу планету.\nПереместите дрон и выберите место для постройки.", "당신의 별에 오신 것을 환영합니다.\n드론을 움직여 꾸미고 싶은 곳을 찾아보세요." },
                TutorialQuestId.BuyBuildObject => new[] {
                    "ショップで最初の1個を買いましょう。\n草・ベンチ・ネオン街灯なら、不足分はOASが支援します。",
                    "Buy your first item in Shop.\nChoose grass, a bench or a neon lamp. OAS covers any chip shortfall for one item.",
                    "在商店购买第一件物品吧。\n选择草地、长椅或霓虹路灯，OAS会为一件物品补足筹码差额。",
                    "Купите первый предмет в магазине.\nВыберите траву, скамейку или неоновый фонарь. OAS покроет нехватку чипов на одну вещь.",
                    "상점에서 첫 물건을 사세요.\n풀·벤치·네온 가로등 중 하나를 사면 부족한 칩은 OAS가 지원합니다." },
                TutorialQuestId.Build => new[] {
                    "購入したものを星に置きましょう。\n「建築」で選び「配置」を押して、場所を決めて確定します。",
                    "Place your purchase on the planet.\nChoose an owned item in Build and press Place, then pick a spot and confirm.",
                    "把购买的物品放到星球上吧。\n在建造中选择已有物品并按放置，再选择位置并确认。",
                    "Разместите покупку на планете.\nВыберите свой предмет в разделе «Строить» и нажмите «Разместить», затем выберите место и подтвердите.",
                    "구매한 물건을 별에 놓으세요.\n건축에서 소지품을 선택하고 배치를 누른 뒤 위치를 정하고 확정하세요." },
                TutorialQuestId.WelcomeStaff => new[] { "来訪者に話しかけましょう。\n一緒に働きたいという申し出を聞いてみてください。「あとで」でも大丈夫です。", "Meet a visitor.\nHear their offer to work together. You can also choose to talk later.", "和来访者聊聊吧。\n听听对方一起工作的提议，也可以选择稍后再说。", "Поговорите с гостем.\nВыслушайте предложение работать вместе. Можно ответить и позже.", "방문객에게 말을 걸어보세요.\n함께 일하고 싶다는 제안을 들어보세요. 나중에 답해도 괜찮습니다." },
                TutorialQuestId.ReadStaffRecord => new[] {
                    "迎えたスタッフの記録を見ましょう。\n左下の「スタッフ」を開き、一覧から相手を選びます。",
                    "View your new staff member's record.\nOpen Staff at the bottom left, then choose them from the list.",
                    "查看新员工的记录吧。\n打开左下角的员工，从列表中选择对方。",
                    "Посмотрите запись нового сотрудника.\nОткройте «Персонал» внизу слева и выберите его в списке.",
                    "새 동료의 기록을 보세요.\n왼쪽 아래 직원을 열고 목록에서 동료를 선택하세요." },
                TutorialQuestId.EarnIncome => new[] {
                    "最初の採掘が終わるのを待ちましょう。\n「スタッフ」で進み具合を確認できます。入金は画面上のチップ残高に反映されます。",
                    "Wait for the first mining cycle to finish.\nCheck its progress in Staff. Your chip balance will increase when it finishes.",
                    "等待首次采矿完成吧。\n在员工中查看进度。入账后屏幕上的筹码余额会增加。",
                    "Дождитесь конца первого цикла добычи.\nПроверьте прогресс в разделе «Персонал». После завершения баланс чипов увеличится.",
                    "첫 채굴이 끝날 때까지 기다리세요.\n직원에서 진행 상황을 확인하세요. 입금되면 화면의 칩 잔액이 늘어납니다." },
                TutorialQuestId.EnterCasino => new[] {
                    "チップを持ってカジノへ行きましょう。\nラジアルの「惑星移動」、またはゲーム内メニューから出発します。迷ったらスロットへ。",
                    "Take your chips to the casino.\nChoose Travel in the radial menu or travel from the in-game menu. Try slots if you are undecided.",
                    "带上筹码去赌场吧。\n在环形菜单中选择星球移动，或从游戏内菜单出发。可以先试试老虎机。",
                    "Отправляйтесь с чипами в казино.\nВыберите «Перелёт» в радиальном меню или отправляйтесь через игровое меню. Можно начать со слота.",
                    "칩을 들고 카지노로 가세요.\n라디얼 메뉴의 행성 이동 또는 게임 내 메뉴에서 출발하세요. 고민되면 슬롯을 해보세요." },
                TutorialQuestId.WinCasino => new[] { "好きな卓で一戦してみましょう。\n最初の一戦は操作をご案内します。迷ったらスロットへ。離席して別の卓を選んでも大丈夫です。", "Try one round at any table.\nWe will guide your first game. Try slots if you are undecided. You can leave and choose another table.", "在喜欢的桌台玩一局吧。\n第一局会有操作指引。也可以先试老虎机，或离席换一桌。", "Сыграйте за любым столом.\nМы подскажем действия в первой игре. Можно начать со слота или уйти и выбрать другой стол.", "원하는 테이블에서 한 판 해보세요.\n첫 게임의 조작을 안내합니다. 고민된다면 슬롯으로 가세요. 자리를 떠나 다른 게임을 골라도 됩니다." },
                TutorialQuestId.ReturnHome => new[] {
                    "チップを星へ持ち帰りましょう。\n卓から離れ、「惑星移動」で自分の星へ戻ります。",
                    "Bring your chips home.\nLeave the table, then return to your planet through Travel.",
                    "把筹码带回星球吧。\n离开桌台，通过星球移动返回自己的星球。",
                    "Верните чипы домой.\nПокиньте стол и вернитесь на свою планету через «Перелёт».",
                    "칩을 별로 가져가세요.\n테이블을 떠나 행성 이동에서 자신의 별로 돌아가세요." },
                TutorialQuestId.BuildAfterReturn => new[] {
                    "ショップでもう一つ購入し、配置しましょう。\n最安商品の不足分は一度だけOASが支援します。持ち物がいっぱいなら先に配置できます。",
                    "Buy one more item in Shop and place it.\nOAS can cover one shortfall for the cheapest item. If your bag is full, place something first.",
                    "在商店再买一件物品并放置吧。\nOAS可为最便宜的商品补足一次差额。背包满了可以先放置物品。",
                    "Купите ещё вещь в магазине и разместите её.\nOAS один раз покроет нехватку на самый дешёвый товар. Если сумка полна, сначала разместите предмет.",
                    "상점에서 물건을 하나 더 사고 배치하세요.\n가장 싼 상품의 부족분은 OAS가 한 번 지원합니다. 가방이 가득 찼다면 먼저 배치하세요." },
                _ => new[] { "", "", "", "", "" }
            };
            return Pick(language, text);
        }
        public static string Game(TutorialCasinoGame game, LocalizationLanguage language)
        {
            var text = game switch
            {
                TutorialCasinoGame.Slot => new[] { "最小のベットを選び、SPIN。\n回り始めたら各リールを止めてみましょう。下の操作でいつでも離席できます。", "Choose the smallest bet, then SPIN.\nStop each reel once it spins. Use the control below to leave at any time.", "选择最小下注额，再按SPIN。\n转动后依次停止各转轴。下方操作可随时离席。", "Выберите минимальную ставку и SPIN.\nОстановите каждый барабан. Команда внизу позволяет уйти в любой момент.", "최소 베팅을 고른 뒤 SPIN.\n돌아가는 릴을 각각 멈춰보세요. 아래 조작으로 언제든 떠날 수 있습니다." },
                TutorialCasinoGame.Roulette => new[] { "赤に一つ賭けて確定。\nホイールを回し、球を落として行方を見ましょう。下の操作で離席できます。", "Place one bet on red and confirm.\nSpin the wheel, drop the ball and watch where it lands. Use the control below to leave.", "只在红色下注并确认。\n转动轮盘、放下球，看看它落在哪里。下方操作可离席。", "Поставьте на красное и подтвердите.\nРаскрутите колесо, запустите шарик и следите за ним. Команда внизу — выход.", "빨강에만 베팅하고 확정하세요.\n휠을 돌리고 공을 떨어뜨려 결과를 보세요. 아래 조작으로 떠날 수 있습니다." },
                TutorialCasinoGame.Chinchiro => new[] { "今回は子としてベット。\n自分の番でサイコロを振り、親の目と比べましょう。下の操作で離席できます。", "Bet as a challenger this round.\nRoll on your turn and compare your dice with the dealer's. Use the control below to leave.", "这一局作为闲家下注。\n轮到你时掷骰子，与庄家的点数比较。下方操作可离席。", "В этом раунде вы играете против банкира.\nСделайте ставку, бросьте кости в свой ход и сравните результат. Команда внизу — выход.", "이번에는 자로 베팅하세요.\n자신의 차례에 주사위를 굴려 오야의 패와 비교하세요. 아래 조작으로 떠날 수 있습니다." },
                TutorialCasinoGame.Poker => new[] { "Check／Callで一局を進めましょう。\n場の札が揃ったら手札を公開し、役を比べます。下の操作で離席できます。", "Use Check or Call to play the hand.\nOnce the board is complete, reveal the hands and compare them. Use the control below to leave.", "用Check或Call推进牌局。\n公共牌发齐后亮出手牌、比较牌型。下方操作可离席。", "Продолжайте раздачу через Check или Call.\nКогда общие карты открыты, сравните комбинации на вскрытии. Команда внизу — выход.", "Check 또는 Call로 한 판을 진행하세요.\n공용 카드가 모두 나오면 패를 공개하고 족보를 비교합니다. 아래 조작으로 떠날 수 있습니다." },
                TutorialCasinoGame.Baccarat => new[] { "Playerに一つ賭けて確定。\n二つの手の合計を見てみましょう。9に近い側が勝ちです。下の操作で離席できます。", "Place one bet on Player and confirm.\nCompare the two totals: the side closer to 9 wins. Use the control below to leave.", "只在Player下注并确认。\n比较两边总点数，接近9的一方获胜。下方操作可离席。", "Поставьте только на Player и подтвердите.\nПобеждает сторона с суммой ближе к 9. Команда внизу — выход.", "Player에만 베팅하고 확정하세요.\n두 패의 합을 비교해보세요. 9에 가까운 쪽이 이깁니다. 아래 조작으로 떠날 수 있습니다." },
                TutorialCasinoGame.Blackjack => new[] { "ベットしたら、13からHitで一枚。\n20になったらStand。21を超えずにディーラーと勝負します。下の操作で離席できます。", "Place a bet, then Hit on 13.\nStand when you reach 20. Beat the dealer without going over 21. Use the control below to leave.", "下注后，13点时选择Hit再拿一张。\n达到20点后Stand，在不超过21点的情况下与庄家比点。下方操作可离席。", "Сделайте ставку и нажмите Hit при 13.\nНа 20 выберите Stand. Победите дилера, не превысив 21. Команда внизу — выход.", "베팅 후 13에서 Hit로 한 장 받으세요.\n20이 되면 Stand. 21을 넘지 않고 딜러와 승부합니다. 아래 조작으로 떠날 수 있습니다." },
                _ => new[] { "", "", "", "", "" }
            };
            return Pick(language, text);
        }
        public static string Detail(LocalizationLanguage lang) => Pick(lang, "星を飾る → 来訪者と話す → スタッフの採掘収入 → カジノ → 星へ。好きな順で行動できます。OAS案内はメニューで中断・再開できます。", "Build → meet visitors → staff mining income → casino → home. You are free to explore. Pause or resume OAS guidance from the menu.", "布置星球 → 结识来访者 → 员工采矿收入 → 赌场 → 返回星球。可以自由行动，在菜单中暂停或恢复OAS指引。", "Стройте → встречайте гостей → получайте доход от добычи → играйте в казино → возвращайтесь домой. Действуйте свободно. Подсказки OAS можно приостановить в меню.", "별 꾸미기 → 방문객과 대화 → 스태프 채굴 수입 → 카지노 → 귀환. 자유롭게 행동해도 됩니다. 메뉴에서 OAS 안내를 중단·재개할 수 있습니다.");
        public static string Pause(LocalizationLanguage lang, bool paused) => paused
            ? Pick(lang, "OAS案内を再開", "Resume OAS guide", "恢复OAS指引", "Продолжить подсказки OAS", "OAS 안내 재개")
            : Pick(lang, "OAS案内を中断", "Pause OAS guide", "暂停OAS指引", "Приостановить подсказки OAS", "OAS 안내 중단");
        public static string Help(LocalizationLanguage lang) => Pick(lang, "案内の詳細", "Guide details", "指引详情", "Подробнее о подсказках", "안내 자세히");
        public static string GreenPoints(LocalizationLanguage lang) => Pick(lang, "緑化", "Greening", "绿化", "Озеленение", "녹화");
        public static string OpenServiceHud(LocalizationLanguage lang, bool mining, bool gamepad)
        {
            string name = mining ? Pick(lang, "スタッフ", "Staff", "员工", "Персонал", "직원")
                : Pick(lang, "ショップ", "Shop", "商店", "Магазин", "상점");
            return gamepad
                ? Pick(lang, $"LT/RT長押し → 「{name}」を選択 → トリガーを離す",
                    $"Hold LT/RT → choose {name} → release the trigger",
                    $"按住LT/RT → 选择{name} → 松开扳机",
                    $"Удерживайте LT/RT → выберите «{name}» → отпустите триггер",
                    $"LT/RT 길게 누르기 → {name} 선택 → 트리거 놓기")
                : Pick(lang, $"左下の「{name}」をクリック",
                    $"Click {name} at the bottom left", $"点击左下角的{name}",
                    $"Нажмите «{name}» внизу слева", $"왼쪽 아래 {name}을 클릭");
        }
        public static string ServiceListHint(LocalizationLanguage lang, bool gamepad) => gamepad
            ? Pick(lang, "左スティック／方向キーで選択　<nobr>決定ボタン</nobr>で操作\n右スティックで詳細をスクロール",
                "Select with left stick/D-pad · Confirm to act\nScroll details with right stick",
                "左摇杆／方向键选择　确认键操作\n右摇杆滚动详情",
                "Левый стик/крестовина — выбор · Подтверждение — действие\nПравый стик — прокрутка описания",
                "왼쪽 스틱/방향키로 선택　확인 버튼으로 조작\n오른쪽 스틱으로 상세 스크롤")
            : Pick(lang, "一覧から選択して操作\n一覧・詳細はカーソルを合わせて<nobr>ホイール</nobr>でスクロール",
                "Select an entry to act\nHover over the list or details and scroll with the wheel",
                "选择列表条目进行操作\n将光标放在列表或详情上并滚动滚轮",
                "Выберите запись для действия\nНаведите курсор на список или описание и прокрутите колесом",
                "목록에서 선택해 조작\n목록이나 상세 위에 커서를 놓고 휠로 스크롤");
        public static string OpenMenu(LocalizationLanguage lang) => Pick(lang, "メニューを開く", "Open menu", "打开菜单", "Открыть меню", "메뉴 열기");
        public static string OpenTravelRadial(LocalizationLanguage lang) => Pick(lang,
            "長押し → 「惑星移動」を選択 → <nobr>離す</nobr>",
            "Hold → choose Travel → release",
            "按住 → 选择星球移动 → <nobr>松开</nobr>",
            "Удерживайте → выберите «Перелёт» → отпустите",
            "길게 누르기 → 행성 이동 선택 → <nobr>놓기</nobr>");
        public static string Back(LocalizationLanguage lang) => Pick(lang, "戻る", "Back", "返回", "Назад", "뒤로");
        public static string ShopPurchaseHint(LocalizationLanguage lang, bool gamepad = true) => gamepad
            ? Pick(lang, "商品を選択 → LT/RTで購入確認\n右スティックで詳細をスクロール",
                "Select an item → LT/RT for purchase confirmation\nScroll details with right stick",
                "选择商品 → LT/RT打开购买确认\n右摇杆滚动详情",
                "Выберите товар → LT/RT для подтверждения покупки\nПравый стик — прокрутка описания",
                "상품 선택 → LT/RT로 구매 확인\n오른쪽 스틱으로 상세 스크롤")
            : Pick(lang, "商品・個数を確認して「購入」\n一覧・詳細はホイールでスクロール",
                "Check item and quantity → Buy\nScroll lists and details with the wheel",
                "核对商品与数量后选择购买\n滚轮滚动列表与详情",
                "Проверьте товар и количество → «Купить»\nКолесо — прокрутка списка и описания",
                "상품과 수량 확인 후 구매\n휠로 목록·상세 스크롤");

        public static string ConfirmPurchase(LocalizationLanguage lang) => Pick(lang,
            "商品・個数・合計チップ・購入先を確認してください",
            "Review the item, quantity, total chips and destination",
            "请核对商品、数量、筹码总额和使用地点",
            "Сверьте товар, количество, сумму чипов и место использования",
            "상품·수량·총 칩·사용할 곳을 확인하세요");
        public static string ConfirmPurchaseHint(LocalizationLanguage lang) => Pick(lang,
            "「確定」で購入\n「取消」で商品選択へ戻る",
            "Confirm to buy\nCancel to return to item selection",
            "确认购买\n取消返回商品选择",
            "«Подтвердить» — покупка\n«Отмена» — возврат к выбору товара",
            "확정하면 구매\n취소하면 상품 선택으로 돌아가기");

        public static string OpenShop(LocalizationLanguage lang) => Pick(lang, "ショップを開く", "Open Shop", "打开商店", "Открыть магазин", "상점 열기");
        public static string OpenStaffRoom(LocalizationLanguage lang) => Pick(lang, "スタッフを開く", "Open Staff", "打开员工", "Открыть Персонал", "직원 열기");
        public static string OpenRecord(LocalizationLanguage lang) => Pick(lang, "このスタッフの台帳を見る", "View this staff record", "查看这位员工的记录", "Открыть запись сотрудника", "이 스태프의 기록 보기");
        public static string SelectItem(LocalizationLanguage lang) => Pick(lang, "おすすめを選ぶ", "Choose a starter item", "选择推荐物品", "Выберите предмет для начала", "추천 아이템 선택");
        public static string Purchase(LocalizationLanguage lang) => Pick(lang, "この商品を購入する", "Buy this item", "购买这件物品", "Купить этот предмет", "이 아이템 구매");
        public static string PlaceItem(LocalizationLanguage lang) => Pick(lang, "選んだものを配置する", "Place selected item", "放置所选物品", "Разместить предмет", "선택한 아이템 배치");
        public static string BuildPlacementHint(LocalizationLanguage lang) => Pick(lang,
            "「配置」を選んで、場所を決めます。",
            "Choose Place, then pick a spot.",
            "选择放置，再决定摆放位置。",
            "Выберите «Разместить», затем укажите место.",
            "배치를 선택한 뒤 놓을 위치를 정하세요.");
        public static string GoCasino(LocalizationLanguage lang) => Pick(lang, "カジノへの移動を選ぶ", "Choose travel to Casino", "选择前往赌场", "Выбрать перелёт в казино", "카지노로 이동 선택");
        public static string GoHome(LocalizationLanguage lang) => Pick(lang, "自分の星へ戻る", "Return to your planet", "返回自己的星球", "Вернуться на свою планету", "자신의 별로 돌아가기");
        public static string Depart(LocalizationLanguage lang) => Pick(lang, "行き先を確認して出発する", "Confirm destination and depart", "确认目的地并出发", "Подтвердить маршрут и вылететь", "목적지 확인 후 출발");
        public static string LeaveTable(LocalizationLanguage lang) => Pick(lang, "卓から離れる", "Leave table", "离开桌台", "Покинуть стол", "테이블에서 떠나기");
        public static string PlayTable(LocalizationLanguage lang) => Pick(lang, "この卓で遊ぶ", "Play at this table", "在这桌游玩", "Сыграть за этим столом", "이 테이블에서 플레이");
        public static string Move(LocalizationLanguage lang) => Pick(lang, "移動する", "Move", "移动", "Двигаться", "이동");
        public static string Talk(LocalizationLanguage lang) => Pick(lang, "近づいて話しかける", "Approach and talk", "靠近并交谈", "Подойти и поговорить", "다가가서 말 걸기");
        public static string RecommendedSlot(LocalizationLanguage lang) => Pick(lang, "おすすめ · スロット\n卓の正面へ向かう", "Recommended · Slots\nApproach the front of the machine", "推荐 · 老虎机\n走到机器正面", "Рекомендуем слот\nПодойдите к передней стороне", "추천 · 슬롯\n기계 정면으로 이동");
        public static string Visitor(LocalizationLanguage lang) => Pick(lang, "来訪者\n会いに行きましょう", "Visitor\nGo and say hello", "来访者\n去打个招呼吧", "Гость\nПодойдите поздороваться", "방문객\n만나러 가세요");
        public static string ScrollToTarget(LocalizationLanguage lang) => Pick(lang, "矢印の方向にスクロール", "Scroll in the arrow's direction", "沿箭头方向滚动", "Прокрутите по стрелке", "화살표 방향으로 스크롤");
        public static string TravelDirection(LocalizationLanguage lang, int direction) => direction switch
        {
            1 => Pick(lang, "左へ向きを変える", "Turn left", "向左转", "Поверните налево", "왼쪽으로 돌아보세요"),
            2 => Pick(lang, "右へ向きを変える", "Turn right", "向右转", "Поверните направо", "오른쪽으로 돌아보세요"),
            3 => Pick(lang, "振り返る", "Turn around", "转身", "Развернитесь", "뒤로 돌아보세요"),
            _ => Pick(lang, "このまま前へ進む", "Continue forward", "继续向前", "Продолжайте вперёд", "그대로 앞으로 이동")
        };
    }
}
