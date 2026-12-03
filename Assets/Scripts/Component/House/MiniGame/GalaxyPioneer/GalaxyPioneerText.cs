using TextImport;

namespace SpaceCasino.House
{
    /// <summary>
    /// 「銀河開拓記」の文言。
    ///
    /// ⚠️ 文言を表（CSV）に出していない理由は <see cref="HouseMiniGameText"/> の注意書きと同じ。
    ///    画面をコードで組み立てるため MultilingualText の手動登録に載らない。
    ///
    /// ⚠️ ログは<b>受信側で</b>組み立てる。参加者の言語はそれぞれ違うので、
    ///    ホストが文字列にしてから配ると全員がホストの言語で読むことになる。
    /// </summary>
    public static class GalaxyPioneerText
    {
        /// <summary>ゲームの題名。</summary>
        public static string Title(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "GALAXY PIONEER",
            LocalizationLanguage.CN => "银河开拓记",
            LocalizationLanguage.RU => "ГАЛАКТИЧЕСКИЙ ПЕРВОПРОХОДЕЦ",
            LocalizationLanguage.KO => "은하 개척기",
            _                       => "銀河開拓記",
        };

        /// <summary>
        /// 配布元の社名。全言語で綴りを変えない（ブランド名は訳さない）。
        /// ⚠️ 文中で繰り返すときは <see cref="VENDOR_SHORT"/>（OAS）を使う。
        ///    フルネームは認定札と貸与の通達だけに置き、そこで略称の正体が分かるようにしてある。
        /// </summary>
        // ⚠️ 実体は筐体側（HouseMiniGameText）にある。ゲーム選択メニューも同じ社名を出すので、
        //    綴りを 2 か所に持たない。
        public const string VENDOR = HouseMiniGameText.VENDOR;
        public const string VENDOR_SHORT = HouseMiniGameText.VENDOR_SHORT;

        /// <summary>
        /// 題名の下に小さく出る一行（認定札）。
        /// このゲームが「配られたもの」であることだけを示し、意味は説明しない。
        /// ⚠️ 社名は必ずフルネームで出す。画面の中で正式名が読める唯一の場所。
        /// </summary>
        public static string Subtitle(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => VENDOR + " — CERTIFIED RECREATIONAL SOFTWARE",
            LocalizationLanguage.CN => VENDOR + " 认定 教育娱乐软件",
            LocalizationLanguage.RU => VENDOR + " — ОДОБРЕННОЕ РАЗВЛЕЧЕНИЕ",
            LocalizationLanguage.KO => VENDOR + " 인정 교육용 오락 소프트",
            _                       => VENDOR + " 認定 教育用娯楽ソフト",
        };

        /// <summary>
        /// ゲーム選択メニューで題名の下に添える一行（種類と人数）。
        /// ⚠️ 中身を語らないこと。メニューは筐体の「型番表」であって、宣伝文ではない。
        /// </summary>
        public static string Summary(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "CO-OP TURN-BASED RPG  /  1-4 PLAYERS",
            LocalizationLanguage.CN => "合作回合制 RPG  /  1～4 人",
            LocalizationLanguage.RU => "КООПЕРАТИВНАЯ ПОШАГОВАЯ RPG  /  1–4 ИГРОКА",
            LocalizationLanguage.KO => "협동 턴제 RPG  /  1~4인",
            _                       => "協力ターン制 RPG  /  1～4 人",
        };

        // ---- 配布元（ORBITAL AMUSEMENT SYSTEMS）の訓練端末 ----
        //
        // 画面は「ORBITAL AMUSEMENT SYSTEMS が配った訓練用ソフト」として組む（Docs/Story_Setting.md §5・§7）。
        // ⚠️ 露骨に語らないこと。配布元は一度も「だから正しい」と言わない。褒めるのは
        //    「排除」であり、その語をそのまま使う。説明を足した瞬間に伏線でなくなる。
        // ⚠️ 金額・現実の所持金を書かないこと（同 §8）。

        /// <summary>
        /// 得点の呼び名。「スコア」ではなく配布元（OAS）の評価点として出す。
        /// ⚠️ トロフィーや記録の内部処理は <see cref="HouseMiniGameText.Score"/> のままでよい。
        ///    ここは画面の呼び名だけ。
        /// </summary>
        public static string Merit(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "MERIT",
            LocalizationLanguage.CN => "功绩点",
            LocalizationLanguage.RU => "ЗАСЛУГИ",
            LocalizationLanguage.KO => "공적점",
            _                       => "功績点",
        };

        /// <summary>セーブに残っている最高点の呼び名。</summary>
        public static string BestMerit(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "BEST MERIT",
            LocalizationLanguage.CN => "最高功绩",
            // ⚠️ Merit（ЗАСЛУГИ）と語幹を揃えること。「結果」にすると別の指標に見える
            LocalizationLanguage.RU => "ЛУЧШИЕ ЗАСЛУГИ",
            LocalizationLanguage.KO => "최고 공적",
            _                       => "最高功績",
        };

        /// <summary>
        /// 得点行の左端。1UP の代わりに、操縦者を番号で呼ぶ。{0} に 6 桁の番号。
        /// ⚠️ 名前で呼ばないこと。台帳が宇宙人を員数で管理しているのと同じ扱いを、
        ///    操縦者にも配布元（OAS）がしている、という一行にする。
        /// ⚠️ 「№」を使わないこと。ドット風フォントに無い。
        /// </summary>
        public static string OperatorFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "OPERATOR No.{0}",
            LocalizationLanguage.CN => "操纵员 No.{0}",
            LocalizationLanguage.RU => "ОПЕРАТОР No.{0}",
            LocalizationLanguage.KO => "조종사 No.{0}",
            _                       => "操縦者 No.{0}",
        };

        /// <summary>
        /// 結果画面の OAS 評価。記録を持ち帰れたかで 2 通り。
        /// ⚠️ 「合格」「不合格」と書かないこと。適性を測られている、という言い方に留める。
        /// </summary>
        public static string Verdict(bool cleared, LocalizationLanguage language)
        {
            if (cleared)
            {
                return language switch
                {
                    LocalizationLanguage.EN => VENDOR_SHORT + " RATING: FIT FOR DEVELOPMENT DUTY",
                    LocalizationLanguage.CN => VENDOR_SHORT + " 评定：具备开拓适性",
                    LocalizationLanguage.RU => "ОЦЕНКА " + VENDOR_SHORT + ": ПРИГОДЕН К ОСВОЕНИЮ",
                    LocalizationLanguage.KO => VENDOR_SHORT + " 평가: 개척 적성 있음",
                    _                       => VENDOR_SHORT + " 評価：開拓適性あり",
                };
            }

            return language switch
            {
                LocalizationLanguage.EN => VENDOR_SHORT + " RATING: RETRAINING ADVISED",
                LocalizationLanguage.CN => VENDOR_SHORT + " 评定：建议再训练",
                LocalizationLanguage.RU => "ОЦЕНКА " + VENDOR_SHORT + ": РЕКОМЕНДОВАНА ПЕРЕПОДГОТОВКА",
                LocalizationLanguage.KO => VENDOR_SHORT + " 평가: 재훈련 권고",
                _                       => VENDOR_SHORT + " 評価：再訓練を推奨",
            };
        }

        /// <summary>
        /// 結果画面に添える検閲の痕跡。捕獲が積み重なった操縦者にだけ出る。
        /// ⚠️ 何が修正されたかは書かない。
        /// </summary>
        public static string RecordAmended(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Records partially amended by " + VENDOR_SHORT + ".",
            LocalizationLanguage.CN => "记录已由 " + VENDOR_SHORT + " 部分修正。",
            LocalizationLanguage.RU => "Записи частично исправлены " + VENDOR_SHORT + ".",
            LocalizationLanguage.KO => "기록은 " + VENDOR_SHORT + "에 의해 일부 수정되었습니다.",
            _                       => "記録は " + VENDOR_SHORT + " により一部修正されました。",
        };

        /// <summary>ティッカーの頭に付ける札。</summary>
        public static string TickerPrefix(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => VENDOR_SHORT + " NOTICE:",
            LocalizationLanguage.CN => VENDOR_SHORT + " 通告：",
            LocalizationLanguage.RU => VENDOR_SHORT + " СООБЩАЕТ:",
            LocalizationLanguage.KO => VENDOR_SHORT + " 통달:",
            _                       => VENDOR_SHORT + " 通達：",
        };

        /// <summary>
        /// 画面下端を流れる OAS の通達。
        /// ⚠️ 1 本 60 字以内。ニュースの吹き出し（ゲームの外側の声）とは別物で、これは
        ///    配布元（OAS）がこの端末に載せた自分自身の言葉。ニュース原稿の文をそのまま流用しないこと。
        /// ⚠️ 嘘は真の文で作る（Docs/Story_NewsScript_Draft.md §1）。個々の文は事実でよい。
        /// </summary>
        public static string[] TickerLines(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => new[]
            {
                "Unregistered lifesigns obstruct development. Remove them as per the manual.",
                "Results on this unit are used to assess the operator's development aptitude.",
                VENDOR_SHORT + " guarantees the safety and reintegration of every collaborator.",
                "This unit is lent free of charge by " + VENDOR + ". Do not remove it.",
                "Operators with outstanding removal records are awarded a rank.",
                "Records are transmitted to " + VENDOR_SHORT + " automatically. No action is required.",
                "Development, for the future of Earth.",
                "Today, too, our collaborators on site are working with a smile.",
                "Operator tendencies are recorded and reflected in the training environment.",
            },
            LocalizationLanguage.CN => new[]
            {
                "未登记的生命反应是开拓的障碍。请依手册予以排除。",
                "本机的成绩将用于评定操纵员的开拓适性。",
                VENDOR_SHORT + " 保证所有协作者的安全与社会复归。",
                "本机由 " + VENDOR + " 无偿出借。不得带离。",
                "排除成绩优异的操纵员将被授予等级。",
                "记录会自动发送至 " + VENDOR_SHORT + "。无需操作。",
                "开拓，为了地球的未来。",
                "今天，现场的协作者们也在微笑着作业。",
                "操纵员的倾向将被记录，并反映到训练环境中。",
            },
            LocalizationLanguage.RU => new[]
            {
                "Незарегистрированные биосигналы мешают освоению. Устраняйте по инструкции.",
                "Результаты на этом аппарате используются для оценки пригодности оператора к освоению.",
                VENDOR_SHORT + " гарантирует безопасность и реинтеграцию каждого сотрудника.",
                "Аппарат предоставлен компанией " + VENDOR + " бесплатно. Выносить запрещено.",
                "Операторам с лучшими показателями устранения присваивается ранг.",
                "Записи передаются в " + VENDOR_SHORT + " автоматически. Действий не требуется.",
                "Освоение — ради будущего Земли.",
                "И сегодня наши сотрудники на местах работают с улыбкой.",
                "Склонности оператора фиксируются и учитываются в тренировочной среде.",
            },
            LocalizationLanguage.KO => new[]
            {
                "미등록 생명 반응은 개척의 장애물입니다. 지침에 따라 배제하십시오.",
                "본 기기의 성적은 조종사의 개척 적성 평가에 사용됩니다.",
                VENDOR_SHORT + "는 모든 협력자의 안전과 사회 복귀를 보장합니다.",
                "본 기기는 " + VENDOR + "가 무상으로 대여한 것입니다. 반출할 수 없습니다.",
                "배제 실적이 우수한 조종사에게는 계급이 부여됩니다.",
                "기록은 자동으로 " + VENDOR_SHORT + "에 전송됩니다. 조작은 필요 없습니다.",
                "개척은, 지구의 미래를 위하여.",
                "오늘도 현지의 협력자들은 웃는 얼굴로 작업하고 있습니다.",
                "조종사의 성향은 기록되어 훈련 환경에 반영됩니다.",
            },
            _ => new[]
            {
                "未登録の生命反応は開拓の障害です。手順書に従い排除してください。",
                "本機の成績は、操縦者の開拓適性の評価に用いられます。",
                VENDOR_SHORT + " は、すべての協力者の安全と社会復帰を保証しています。",
                "本機は " + VENDOR + " より無償で貸与されています。持ち出しはできません。",
                "排除実績の優秀な操縦者には、階級が付与されます。",
                "記録は自動的に " + VENDOR_SHORT + " へ送信されます。操作は不要です。",
                "開拓は、地球の未来のために。",
                "今日も、現地の協力者たちは笑顔で作業にあたっています。",
                "操縦者の傾向は記録され、訓練環境へ反映されます。",
            },
        };

        /// <summary>
        /// 検閲の痕跡が混ざった通達。捕獲した操縦者にだけ混ぜる。
        /// ⚠️ 黒塗りは文字で描かないこと（■ は EN / RU のフォントに無い）。
        ///    角括弧の札 <c>[削除済]</c> で表す。
        /// </summary>
        public static string[] TickerCensoredLines(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => new[]
            {
                "No issues have been confirmed regarding the [REDACTED] of collaborators.",
                "The lifesign in Sector [REDACTED] was processed as per the manual.",
                "Part of this notice has been omitted at the discretion of " + VENDOR_SHORT + ".",
            },
            LocalizationLanguage.CN => new[]
            {
                "关于协作者的 [已删除]，未确认存在问题。",
                "第 [已删除] 区的生命反应已依手册处理。",
                "本通告的一部分已依 " + VENDOR_SHORT + " 判断省略。",
            },
            LocalizationLanguage.RU => new[]
            {
                "Проблем, связанных с [УДАЛЕНО] сотрудников, не выявлено.",
                "Биосигнал в секторе [УДАЛЕНО] обработан по инструкции.",
                "Часть этого сообщения опущена по решению " + VENDOR_SHORT + ".",
            },
            LocalizationLanguage.KO => new[]
            {
                "협력자의 [삭제됨]에 관하여 문제는 확인되지 않았습니다.",
                "제 [삭제됨] 구획의 생명 반응은 지침에 따라 처리되었습니다.",
                "본 통달의 일부는 " + VENDOR_SHORT + "의 판단에 따라 생략되었습니다.",
            },
            _ => new[]
            {
                "協力者の [削除済] について、問題は確認されていません。",
                "第 [削除済] 区画の生命反応は、手順書に従い処理されました。",
                "本通達の一部は、" + VENDOR_SHORT + " の判断により省略されています。",
            },
        };

        /// <summary>
        /// ぬしの行の記録が一瞬だけ化けるときの文面。{0} に捕獲済みの種族名。
        /// <see cref="FloorFlavor"/> の最終行と同じ形で、名詞だけが変わる。
        /// </summary>
        public static string BossLogRevealFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "LOG: {0}. Remove it as per the manual.",
            LocalizationLanguage.CN => "记录：{0}。请依手册予以排除。",
            LocalizationLanguage.RU => "ЖУРНАЛ: {0}. Устранить по инструкции.",
            LocalizationLanguage.KO => "기록: {0}. 지침에 따라 배제할 것.",
            _                       => "記録：{0}。手順書に従い、排除してください。",
        };

        // ---- 見出し・ラベル ----

        /// <summary>区画の見出し。{0} に区画番号。</summary>
        public static string SectorFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "SECTOR {0}",
            LocalizationLanguage.CN => "第 {0} 区",
            LocalizationLanguage.RU => "СЕКТОР {0}",
            LocalizationLanguage.KO => "제 {0} 구획",
            _                       => "第 {0} 区画",
        };

        /// <summary>ターン数の見出し。{0} にターン数。</summary>
        public static string TurnFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "TURN {0}",
            LocalizationLanguage.CN => "第 {0} 回合",
            LocalizationLanguage.RU => "ХОД {0}",
            LocalizationLanguage.KO => "{0} 턴",
            _                       => "{0} ターン目",
        };

        /// <summary>階級（レベル）の略記。</summary>
        public static string RankShort(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "RANK",
            LocalizationLanguage.CN => "等级",
            LocalizationLanguage.RU => "РАНГ",
            LocalizationLanguage.KO => "등급",
            _                       => "階級",
        };

        /// <summary>エネルギーの略記。全言語共通（短さを優先）。</summary>
        public const string EnergyShort = "EN";

        /// <summary>
        /// 状態が届くのを待っているあいだ。
        /// ⚠️ 「ホストが始めるのを待っています」と混ぜないこと。あちらは募集中の待ち、
        ///    こちらは通信の待ちで、直すべきことが違う。
        /// </summary>
        public static string LoadingState(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Receiving the current state...",
            LocalizationLanguage.CN => "正在接收当前状态……",
            LocalizationLanguage.RU => "Получение текущего состояния...",
            LocalizationLanguage.KO => "현재 상태를 받는 중...",
            _                       => "いまの状況を受け取っています…",
        };

        /// <summary>敵の行の見出し。</summary>
        public static string Enemies(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "SECTOR OBSTACLES",
            LocalizationLanguage.CN => "区内障碍",
            LocalizationLanguage.RU => "ПРЕПЯТСТВИЯ",
            LocalizationLanguage.KO => "구획 장애물",
            _                       => "区画の障害",
        };

        /// <summary>弱体化していることの短い印。{0} に残りターン数。</summary>
        public static string WeakenedShortFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "WEAK{0}",
            LocalizationLanguage.CN => "弱化{0}",
            LocalizationLanguage.RU => "ОСЛ{0}",
            LocalizationLanguage.KO => "약화{0}",
            _                       => "弱体{0}",
        };

        /// <summary>
        /// 区画に長居して環境が悪化していることの表示。{0} に段数。
        /// ⚠️ 出さないと、急に痛くなった理由がプレイヤーから見えない。
        /// </summary>
        public static string EnrageWarningFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "CONDITIONS WORSENING +{0}",
            LocalizationLanguage.CN => "环境恶化 +{0}",
            LocalizationLanguage.RU => "УСЛОВИЯ УХУДШАЮТСЯ +{0}",
            LocalizationLanguage.KO => "환경 악화 +{0}",
            _                       => "環境悪化 +{0}",
        };

        /// <summary>
        /// 傾向適応の表示。{0} に外殻硬化、{1} に毒性強化の段数。どちらも 0 なら出さない。
        /// 敵の見出しの横に添えるので短く。
        /// </summary>
        public static string AdaptationFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "HARDEN Lv{0}  TOXIC Lv{1}",
            LocalizationLanguage.CN => "硬化 Lv{0}  毒性 Lv{1}",
            LocalizationLanguage.RU => "БРОНЯ Ур.{0}  ЯД Ур.{1}",
            LocalizationLanguage.KO => "경화 Lv{0}  독성 Lv{1}",
            _                       => "硬化 Lv{0}  毒性 Lv{1}",
        };

        /// <summary>敵の予告の書式。{0} に予告の名前。</summary>
        public static string NextIntentFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "NEXT: {0}",
            LocalizationLanguage.CN => "下一步: {0}",
            LocalizationLanguage.RU => "ДАЛЕЕ: {0}",
            LocalizationLanguage.KO => "다음: {0}",
            _                       => "次: {0}",
        };

        /// <summary>敵の予告の名前。短くすること（敵の行に収める）。</summary>
        public static string IntentName(PioneerEnemyIntent intent, LocalizationLanguage language)
        {
            return intent switch
            {
                PioneerEnemyIntent.Strike => language switch
                {
                    LocalizationLanguage.EN => "HIT",
                    LocalizationLanguage.CN => "单体",
                    LocalizationLanguage.RU => "УДАР",
                    LocalizationLanguage.KO => "단일",
                    _                       => "単体",
                },
                PioneerEnemyIntent.Sweep => language switch
                {
                    LocalizationLanguage.EN => "ALL",
                    LocalizationLanguage.CN => "全体",
                    LocalizationLanguage.RU => "ПО ВСЕМ",
                    LocalizationLanguage.KO => "전체",
                    _                       => "全体",
                },
                PioneerEnemyIntent.Charge => language switch
                {
                    LocalizationLanguage.EN => "CHARGE",
                    LocalizationLanguage.CN => "蓄力",
                    LocalizationLanguage.RU => "ЗАРЯД",
                    LocalizationLanguage.KO => "충전",
                    _                       => "溜め",
                },
                PioneerEnemyIntent.Heavy => language switch
                {
                    LocalizationLanguage.EN => "HEAVY!",
                    LocalizationLanguage.CN => "强击！",
                    LocalizationLanguage.RU => "СИЛЬНЫЙ!",
                    LocalizationLanguage.KO => "강타!",
                    _                       => "強打！",
                },
                PioneerEnemyIntent.Mend => language switch
                {
                    LocalizationLanguage.EN => "MEND",
                    LocalizationLanguage.CN => "治疗",
                    LocalizationLanguage.RU => "ЛЕЧЕНИЕ",
                    LocalizationLanguage.KO => "회복",
                    _                       => "回復",
                },
                PioneerEnemyIntent.Weaken => language switch
                {
                    LocalizationLanguage.EN => "WEAKEN",
                    LocalizationLanguage.CN => "弱化",
                    LocalizationLanguage.RU => "ОСЛАБЛ.",
                    LocalizationLanguage.KO => "약화",
                    _                       => "弱体",
                },
                PioneerEnemyIntent.Cover => language switch
                {
                    LocalizationLanguage.EN => "COVER",
                    LocalizationLanguage.CN => "掩护",
                    LocalizationLanguage.RU => "ПРИКРЫТ.",
                    LocalizationLanguage.KO => "엄호",
                    _                       => "かばう",
                },
                PioneerEnemyIntent.Reflect => language switch
                {
                    LocalizationLanguage.EN => "REFLECT",
                    LocalizationLanguage.CN => "反射",
                    LocalizationLanguage.RU => "ОТРАЖ.",
                    LocalizationLanguage.KO => "반사",
                    _                       => "はねかえす",
                },
                PioneerEnemyIntent.Drain => language switch
                {
                    LocalizationLanguage.EN => "DRAIN EN",
                    LocalizationLanguage.CN => "夺取EN",
                    LocalizationLanguage.RU => "ОТБОР EN",
                    LocalizationLanguage.KO => "EN 탈취",
                    _                       => "EN奪取",
                },
                PioneerEnemyIntent.Burst => language switch
                {
                    LocalizationLanguage.EN => "BURST!",
                    LocalizationLanguage.CN => "自毁！",
                    LocalizationLanguage.RU => "ПОДРЫВ!",
                    LocalizationLanguage.KO => "자괴!",
                    _                       => "自壊！",
                },
                // ⚠️ 秒読みは数値を添えて出すこと。IntentName だけでは
                //    あと何ターンで倒し切ればよいのかが伝わらない。数値を足すのは
                //    画面側（GalaxyPioneerUI.RenderEnemies が EnemyIntentValues を連結する）。
                PioneerEnemyIntent.Countdown => language switch
                {
                    LocalizationLanguage.EN => "BURST IN",
                    LocalizationLanguage.CN => "自毁倒数",
                    LocalizationLanguage.RU => "ПОДРЫВ ЧЕРЕЗ",
                    LocalizationLanguage.KO => "자괴까지",
                    _                       => "自壊まで",
                },
                _ => string.Empty,
            };
        }


        /// <summary>観戦中であることの表示。</summary>
        public static string Spectating(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "SPECTATING",
            LocalizationLanguage.CN => "观战中",
            LocalizationLanguage.RU => "НАБЛЮДЕНИЕ",
            LocalizationLanguage.KO => "관전 중",
            _                       => "観戦中",
        };

        /// <summary>隊に加わるボタン。</summary>
        public static string Join(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "JOIN",
            LocalizationLanguage.CN => "加入",
            LocalizationLanguage.RU => "ВСТУПИТЬ",
            LocalizationLanguage.KO => "참가하기",
            _                       => "参加する",
        };

        /// <summary>対象選択をやめて戻るボタン。</summary>
        public static string Back(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "BACK",
            LocalizationLanguage.CN => "返回",
            LocalizationLanguage.RU => "НАЗАД",
            LocalizationLanguage.KO => "뒤로",
            _                       => "もどる",
        };

        /// <summary>敵を選ばせる案内。</summary>
        public static string ChooseEnemy(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Choose the one to strike.",
            LocalizationLanguage.CN => "请选择要攻击的目标。",
            LocalizationLanguage.RU => "Выберите цель для удара.",
            LocalizationLanguage.KO => "공격할 대상을 고르세요.",
            _                       => "狙う相手を選んでください。",
        };

        /// <summary>補給の相手を選ばせる案内。</summary>
        public static string ChooseMember(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Choose who to resupply. A downed member is brought back.",
            LocalizationLanguage.CN => "请选择补给对象。倒下的同伴会被扶起。",
            LocalizationLanguage.RU => "Кого снабдить? Павшего поднимут на ноги.",
            LocalizationLanguage.KO => "보급할 대상을 고르세요. 쓰러진 대원은 일으켜 세웁니다.",
            _                       => "補給する相手を選んでください。倒れている人は立て直します。",
        };

        /// <summary>隊が満員であることの表示。</summary>
        public static string PartyFull(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "The team is full.",
            LocalizationLanguage.CN => "队伍已满员。",
            LocalizationLanguage.RU => "Отряд заполнен.",
            LocalizationLanguage.KO => "대원이 가득 찼습니다.",
            _                       => "隊は満員です",
        };

        /// <summary>誰も居ないときの募集文。</summary>
        public static string RecruitingHint(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Assemble the survey team and begin development.",
            LocalizationLanguage.CN => "组建勘察队，开始开拓作业。",
            LocalizationLanguage.RU => "Соберите отряд и начните освоение.",
            LocalizationLanguage.KO => "조사대를 편성하고 개척을 시작하세요.",
            _                       => "調査隊を編成して、開拓を始めましょう。",
        };

        // ---- 結果 ----

        /// <summary>
        /// 記録を持ち帰れたときの見出し。
        /// ⚠️ 「踏破」「完了」と書かないこと。周回に終わりが無いので、どこまで行っても
        ///    完了しない。持ち帰ったのは記録であって、開拓が終わったわけではない。
        /// </summary>
        public static string ResultCleared(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "RECORDS RECOVERED",
            LocalizationLanguage.CN => "记录回收",
            LocalizationLanguage.RU => "ДАННЫЕ ДОСТАВЛЕНЫ",
            LocalizationLanguage.KO => "기록 회수",
            _                       => "記録回収",
        };

        /// <summary>
        /// 全滅・打ち切りで終わったときの見出し。
        /// ⚠️ 「撤退」と書かないこと。撤退は<b>成功側</b>の選択（持ち帰る）の呼び名に
        ///    なったので、失敗の見出しに使うと画面の言葉が真逆にぶつかる。
        /// </summary>
        public static string ResultDefeated(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "SIGNAL LOST",
            LocalizationLanguage.CN => "通信中断",
            LocalizationLanguage.RU => "СВЯЗЬ ПОТЕРЯНА",
            LocalizationLanguage.KO => "통신 두절",
            _                       => "通信途絶",
        };

        // ---- 進退の決断 ----

        /// <summary>決断を促す一行。</summary>
        public static string DecisionPrompt(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Push deeper, or bring the records home?",
            LocalizationLanguage.CN => "是继续深入，还是把记录带回去？",
            LocalizationLanguage.RU => "Идти дальше или доставить данные домой?",
            LocalizationLanguage.KO => "더 나아갈 것인가, 기록을 가지고 돌아갈 것인가.",
            _                       => "このまま進むか、記録を持ち帰るか。",
        };

        /// <summary>
        /// 決断のときに出す注意書き。{0} に、いま持ち帰れば確定する点。{1} に
        /// 全滅したとき手元に残る割合（百分率）。
        /// ⚠️ 割合は必ず出すこと。出さないと「進んで失敗すると何を失うのか」が
        ///    画面のどこにも無く、押し引きの判断ができない。
        /// </summary>
        public static string DecisionRiskFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Bring home now: {0}   /   Lose the team: {1}% of it",
            LocalizationLanguage.CN => "现在带回：{0}   /   全灭时仅剩 {1}%",
            LocalizationLanguage.RU => "Доставить сейчас: {0}   /   При гибели останется {1}%",
            LocalizationLanguage.KO => "지금 가지고 돌아가면 {0}   /   전멸하면 {1}%",
            _                       => "いま持ち帰ると {0}   /   全滅すると {1}%",
        };

        // ---- 強化 ----

        /// <summary>強化を促す一行。</summary>
        public static string UpgradePrompt(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Choose one upgrade.",
            LocalizationLanguage.CN => "选择一项强化。",
            LocalizationLanguage.RU => "Выберите одно улучшение.",
            LocalizationLanguage.KO => "강화를 하나 고르세요.",
            _                       => "強化をひとつ選ぶ。",
        };

        /// <summary>強化を選んでいるあいだ、見出しの下に出す一行。</summary>
        public static string UpgradeFlavor(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Sector secured. Refit the team.",
            LocalizationLanguage.CN => "本区开拓完成。重整装备。",
            LocalizationLanguage.RU => "Сектор освоен. Время переоснастки.",
            LocalizationLanguage.KO => "구획 정비 완료. 장비를 재편한다.",
            _                       => "区画の整備が終わった。装備を組み直す。",
        };

        /// <summary>
        /// 強化を取り切った隊員に出す一行。
        /// ⚠️ 「他の人を待っている」と混ぜないこと。あちらは自分の番が済んだ待ち、
        ///    こちらは<b>そもそも選ぶものが無い</b>状態で、遊ぶ側にできることが違う。
        /// </summary>
        public static string UpgradeExhausted(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "Nothing left to install. Waiting for the others.",
            LocalizationLanguage.CN => "已经没有可加装的强化。等待其他人。",
            LocalizationLanguage.RU => "Устанавливать больше нечего. Ожидание остальных.",
            LocalizationLanguage.KO => "더 달 수 있는 강화가 없다. 다른 사람을 기다린다.",
            _                       => "積める強化はもう無い。ほかの人を待っている。",
        };

        /// <summary>強化の名前。</summary>
        public static string UpgradeName(PioneerUpgrade upgrade, LocalizationLanguage language)
        {
            return upgrade switch
            {
                PioneerUpgrade.Attack => language switch
                {
                    LocalizationLanguage.EN => "FIREPOWER",
                    LocalizationLanguage.CN => "火力强化",
                    LocalizationLanguage.RU => "ОГНЕВАЯ МОЩЬ",
                    LocalizationLanguage.KO => "화력 강화",
                    _                       => "火力強化",
                },
                PioneerUpgrade.MaxHp => language switch
                {
                    LocalizationLanguage.EN => "PLATING",
                    LocalizationLanguage.CN => "装甲增设",
                    LocalizationLanguage.RU => "БРОНЯ",
                    LocalizationLanguage.KO => "장갑 증설",
                    _                       => "装甲増設",
                },
                PioneerUpgrade.SkillPower => language switch
                {
                    LocalizationLanguage.EN => "SWEEP AMP",
                    LocalizationLanguage.CN => "扫荡波增幅",
                    LocalizationLanguage.RU => "УСИЛЕНИЕ ЗАЧИСТКИ",
                    LocalizationLanguage.KO => "소탕파 증폭",
                    _                       => "掃討波増幅",
                },
                PioneerUpgrade.RestHeal => language switch
                {
                    LocalizationLanguage.EN => "SUPPLY BOOST",
                    LocalizationLanguage.CN => "补给增量",
                    LocalizationLanguage.RU => "БОЛЬШЕ ПРИПАСОВ",
                    LocalizationLanguage.KO => "보급 증량",
                    _                       => "補給増量",
                },
                PioneerUpgrade.GuardEnergy => language switch
                {
                    LocalizationLanguage.EN => "CHARGED COVER",
                    LocalizationLanguage.CN => "蓄电掩蔽",
                    LocalizationLanguage.RU => "ЗАРЯДНОЕ УКРЫТИЕ",
                    LocalizationLanguage.KO => "축전 차폐",
                    _                       => "蓄電しゃへい",
                },
                PioneerUpgrade.EnergyCap => language switch
                {
                    LocalizationLanguage.EN => "CELL BAY",
                    LocalizationLanguage.CN => "电池增设",
                    LocalizationLanguage.RU => "ДОП. БАТАРЕЯ",
                    LocalizationLanguage.KO => "전지 증설",
                    _                       => "電池増設",
                },
                PioneerUpgrade.FloorClearHeal => language switch
                {
                    LocalizationLanguage.EN => "FIELD REPAIR",
                    LocalizationLanguage.CN => "野战修复",
                    LocalizationLanguage.RU => "ПОЛЕВОЙ РЕМОНТ",
                    LocalizationLanguage.KO => "정비 절차 개선",
                    _                       => "整備手順の改善",
                },
                PioneerUpgrade.LifeSteal => language switch
                {
                    LocalizationLanguage.EN => "RECLAIMER",
                    LocalizationLanguage.CN => "回收机构",
                    LocalizationLanguage.RU => "РЕКУПЕРАТОР",
                    LocalizationLanguage.KO => "회수 기구",
                    _                       => "回収機構",
                },
                PioneerUpgrade.SteadyAim => language switch
                {
                    LocalizationLanguage.EN => "STEADY AIM",
                    LocalizationLanguage.CN => "瞄准稳定",
                    LocalizationLanguage.RU => "ТОЧНЫЙ ПРИЦЕЛ",
                    LocalizationLanguage.KO => "조준 안정",
                    _                       => "照準安定",
                },
                PioneerUpgrade.WardWeaken => language switch
                {
                    LocalizationLanguage.EN => "SPORE WARD",
                    LocalizationLanguage.CN => "防菌处理",
                    LocalizationLanguage.RU => "ЗАЩИТА ОТ СПОР",
                    LocalizationLanguage.KO => "방균 처리",
                    _                       => "防菌処理",
                },
                PioneerUpgrade.HeavyGuard => language switch
                {
                    LocalizationLanguage.EN => "SHOCK FOAM",
                    LocalizationLanguage.CN => "缓冲装甲",
                    LocalizationLanguage.RU => "АМОРТИЗАТОР",
                    LocalizationLanguage.KO => "충격 흡수재",
                    _                       => "衝撃吸収材",
                },
                PioneerUpgrade.FullEnergyOnFloor => language switch
                {
                    LocalizationLanguage.EN => "GENERATOR",
                    LocalizationLanguage.CN => "发电机增强",
                    LocalizationLanguage.RU => "ГЕНЕРАТОР",
                    LocalizationLanguage.KO => "발전기 증강",
                    _                       => "発電機の増強",
                },
                _ => "???",
            };
        }

        /// <summary>
        /// 強化の効き目を 1 行で。
        /// ⚠️ 数値を書くこと。「攻撃が上がる」だけでは、3 択のどれを取るかを比べられない。
        /// ⚠️ 短くすること。ボタンの幅は 250px しかなく、折り返すと段数の表示が押し出される。
        /// </summary>
        public static string UpgradeHint(PioneerUpgrade upgrade, LocalizationLanguage language)
        {
            return upgrade switch
            {
                PioneerUpgrade.Attack => language switch
                {
                    LocalizationLanguage.EN => "ATK +20%",
                    LocalizationLanguage.CN => "攻击 +20%",
                    LocalizationLanguage.RU => "Атака +20%",
                    LocalizationLanguage.KO => "공격 +20%",
                    _                       => "こうげき +20%",
                },
                PioneerUpgrade.MaxHp => language switch
                {
                    LocalizationLanguage.EN => "MAX HP +25%",
                    LocalizationLanguage.CN => "最大HP +25%",
                    LocalizationLanguage.RU => "Макс. HP +25%",
                    LocalizationLanguage.KO => "최대 HP +25%",
                    _                       => "最大HP +25%",
                },
                PioneerUpgrade.SkillPower => language switch
                {
                    LocalizationLanguage.EN => "Sweep +25%",
                    LocalizationLanguage.CN => "扫荡波 +25%",
                    LocalizationLanguage.RU => "Зачистка +25%",
                    LocalizationLanguage.KO => "소탕파 +25%",
                    _                       => "掃討波 +25%",
                },
                PioneerUpgrade.RestHeal => language switch
                {
                    LocalizationLanguage.EN => "Resupply +40%",
                    LocalizationLanguage.CN => "补给回复 +40%",
                    LocalizationLanguage.RU => "Снабжение +40%",
                    LocalizationLanguage.KO => "보급 회복 +40%",
                    _                       => "ほきゅう +40%",
                },
                // ⚠️ 「+2」と書かないこと。すぐ下の EN 上限の「+2」は<b>増分</b>だが、
                //    こちらは強化した結果<b>戻る量そのもの</b>が 2 になる（素は 1）。
                //    同じ書き方で並べると、どちらも増分だと読まれる。
                PioneerUpgrade.GuardEnergy => language switch
                {
                    LocalizationLanguage.EN => "Cover restores EN 2",
                    LocalizationLanguage.CN => "掩蔽时回复 EN 2",
                    LocalizationLanguage.RU => "Укрытие даёт EN 2",
                    LocalizationLanguage.KO => "차폐로 EN 2 회복",
                    _                       => "しゃへいで EN が 2 戻る",
                },
                PioneerUpgrade.EnergyCap => language switch
                {
                    LocalizationLanguage.EN => "EN cap +2",
                    LocalizationLanguage.CN => "EN 上限 +2",
                    LocalizationLanguage.RU => "Предел EN +2",
                    LocalizationLanguage.KO => "EN 상한 +2",
                    _                       => "EN上限 +2",
                },
                PioneerUpgrade.FloorClearHeal => language switch
                {
                    LocalizationLanguage.EN => "Sector heal +20%",
                    LocalizationLanguage.CN => "开拓后回复 +20%",
                    LocalizationLanguage.RU => "Лечение сектора +20%",
                    LocalizationLanguage.KO => "구획 회복 +20%",
                    _                       => "区画の回復 +20%",
                },
                PioneerUpgrade.LifeSteal => language switch
                {
                    LocalizationLanguage.EN => "Absorb 20% (single)",
                    LocalizationLanguage.CN => "单体攻击吸收 20%",
                    LocalizationLanguage.RU => "Поглощение 20%",
                    LocalizationLanguage.KO => "단일 공격 20% 흡수",
                    _                       => "単体こうげきの20%を吸収",
                },
                PioneerUpgrade.SteadyAim => language switch
                {
                    LocalizationLanguage.EN => "Always max roll",
                    LocalizationLanguage.CN => "攻击固定最大值",
                    LocalizationLanguage.RU => "Урон всегда максимум",
                    LocalizationLanguage.KO => "공격이 최댓값 고정",
                    _                       => "こうげきが最大で固定",
                },
                PioneerUpgrade.WardWeaken => language switch
                {
                    LocalizationLanguage.EN => "Immune to weaken",
                    LocalizationLanguage.CN => "不会被弱化",
                    LocalizationLanguage.RU => "Не ослабляется",
                    LocalizationLanguage.KO => "약화 무효",
                    _                       => "弱体を受けない",
                },
                PioneerUpgrade.HeavyGuard => language switch
                {
                    LocalizationLanguage.EN => "Heavy hit halved",
                    LocalizationLanguage.CN => "强击伤害减半",
                    LocalizationLanguage.RU => "Тяжёлый удар -50%",
                    LocalizationLanguage.KO => "강타 피해 절반",
                    _                       => "強打の被害 半減",
                },
                PioneerUpgrade.FullEnergyOnFloor => language switch
                {
                    LocalizationLanguage.EN => "Full EN each sector",
                    LocalizationLanguage.CN => "进入新区时 EN 全满",
                    LocalizationLanguage.RU => "Полный EN в секторе",
                    LocalizationLanguage.KO => "구획 시작 시 EN 가득",
                    _                       => "区画開始時に EN 満タン",
                },
                _ => string.Empty,
            };
        }

        /// <summary>
        /// 強化の札に添える段数。上限ありは「次/上限」、上限なしは「次が何段目か」だけ。
        /// ⚠️ 上限なしを「n/∞」と書かないこと。「∞」はドット風フォントに無く豆腐になる。
        /// ⚠️ 短くすること。ボタンの幅は 250px で、効き目の 1 行と同じ行に並ぶ。
        /// </summary>
        public static string UpgradeStackLabel(int next, int max, LocalizationLanguage language)
        {
            if (max != GalaxyPioneerContent.UPGRADE_STACKS_UNLIMITED) return $"{next}/{max}";

            return language switch
            {
                LocalizationLanguage.EN => $"Lv{next}",
                LocalizationLanguage.CN => $"第{next}段",
                LocalizationLanguage.RU => $"Ур.{next}",
                LocalizationLanguage.KO => $"{next}단계",
                _                       => $"{next}段目",
            };
        }

        /// <summary>周回数の見出し。{0} に周回数。1 周目では出さない。</summary>
        public static string LoopFormat(LocalizationLanguage language) => language switch
        {
            LocalizationLanguage.EN => "LAP {0}",
            LocalizationLanguage.CN => "第 {0} 周",
            LocalizationLanguage.RU => "КРУГ {0}",
            LocalizationLanguage.KO => "{0} 바퀴째",
            _                       => "{0} 周目",
        };

        // ---- コマンド ----

        /// <summary>コマンドの名前。</summary>
        public static string CommandName(PioneerCommand command, LocalizationLanguage language)
        {
            return command switch
            {
                PioneerCommand.Attack => language switch
                {
                    LocalizationLanguage.EN => "STRIKE",
                    LocalizationLanguage.CN => "攻击",
                    LocalizationLanguage.RU => "УДАР",
                    LocalizationLanguage.KO => "공격",
                    _                       => "こうげき",
                },
                PioneerCommand.Skill => language switch
                {
                    LocalizationLanguage.EN => "SWEEP",
                    LocalizationLanguage.CN => "扫荡波",
                    LocalizationLanguage.RU => "ЗАЧИСТКА",
                    LocalizationLanguage.KO => "소탕파",
                    _                       => "掃討波",
                },
                PioneerCommand.Guard => language switch
                {
                    LocalizationLanguage.EN => "COVER",
                    LocalizationLanguage.CN => "掩蔽",
                    LocalizationLanguage.RU => "УКРЫТИЕ",
                    LocalizationLanguage.KO => "차폐",
                    _                       => "しゃへい",
                },
                PioneerCommand.Rest => language switch
                {
                    LocalizationLanguage.EN => "RESUPPLY",
                    LocalizationLanguage.CN => "补给",
                    LocalizationLanguage.RU => "СНАБЖЕНИЕ",
                    LocalizationLanguage.KO => "보급",
                    _                       => "ほきゅう",
                },
                PioneerCommand.Retreat => language switch
                {
                    LocalizationLanguage.EN => "BRING HOME",
                    LocalizationLanguage.CN => "带回记录",
                    LocalizationLanguage.RU => "ДОСТАВИТЬ",
                    LocalizationLanguage.KO => "가지고 돌아간다",
                    _                       => "もちかえる",
                },
                PioneerCommand.Advance => language switch
                {
                    LocalizationLanguage.EN => "PUSH ON",
                    LocalizationLanguage.CN => "继续深入",
                    LocalizationLanguage.RU => "ИДТИ ДАЛЬШЕ",
                    LocalizationLanguage.KO => "더 나아간다",
                    _                       => "すすむ",
                },
                _ => string.Empty,
            };
        }

        /// <summary>コマンドの説明（ボタンの下に小さく出す）。</summary>
        public static string CommandHint(PioneerCommand command, LocalizationLanguage language)
        {
            return command switch
            {
                PioneerCommand.Attack => language switch
                {
                    LocalizationLanguage.EN => "Pick a target",
                    LocalizationLanguage.CN => "选择目标",
                    LocalizationLanguage.RU => "Выбор цели",
                    LocalizationLanguage.KO => "대상 선택",
                    _                       => "相手を選ぶ",
                },
                PioneerCommand.Skill => language switch
                {
                    LocalizationLanguage.EN => "All / EN-" + GalaxyPioneerContent.SKILL_ENERGY_COST,
                    LocalizationLanguage.CN => "全体 / EN-" + GalaxyPioneerContent.SKILL_ENERGY_COST,
                    LocalizationLanguage.RU => "По всем / EN-" + GalaxyPioneerContent.SKILL_ENERGY_COST,
                    LocalizationLanguage.KO => "전체 / EN-" + GalaxyPioneerContent.SKILL_ENERGY_COST,
                    _                       => "全体 / EN-" + GalaxyPioneerContent.SKILL_ENERGY_COST,
                },
                PioneerCommand.Guard => language switch
                {
                    LocalizationLanguage.EN => "Halve damage / EN+1",
                    LocalizationLanguage.CN => "伤害减半 / EN+1",
                    LocalizationLanguage.RU => "Урон вдвое / EN+1",
                    LocalizationLanguage.KO => "피해 절반 / EN+1",
                    _                       => "被害半減 / EN+1",
                },
                PioneerCommand.Rest => language switch
                {
                    LocalizationLanguage.EN => "Heal / revive",
                    LocalizationLanguage.CN => "回复 / 扶起",
                    LocalizationLanguage.RU => "Лечить / поднять",
                    LocalizationLanguage.KO => "회복 / 부활",
                    _                       => "回復 / 立て直し",
                },
                PioneerCommand.Retreat => language switch
                {
                    LocalizationLanguage.EN => "Score is locked in",
                    LocalizationLanguage.CN => "记录就此确定",
                    LocalizationLanguage.RU => "Результат зачтётся",
                    LocalizationLanguage.KO => "기록이 확정된다",
                    _                       => "記録が確定する",
                },
                PioneerCommand.Advance => language switch
                {
                    LocalizationLanguage.EN => "Deeper, for more",
                    LocalizationLanguage.CN => "越深，收获越大",
                    LocalizationLanguage.RU => "Глубже — больше",
                    LocalizationLanguage.KO => "깊을수록 크게",
                    _                       => "深いほど大きく",
                },
                _ => string.Empty,
            };
        }

        // ---- 敵 ----

        /// <summary>敵の名前。種別番号は <see cref="GalaxyPioneerContent"/> の並びと対応する。</summary>
        public static string EnemyName(int kind, LocalizationLanguage language)
        {
            return kind switch
            {
                0 => language switch
                {
                    LocalizationLanguage.EN => "Rubble Mass",
                    LocalizationLanguage.CN => "岩块",
                    LocalizationLanguage.RU => "Каменная глыба",
                    LocalizationLanguage.KO => "암괴",
                    _                       => "岩塊",
                },
                1 => language switch
                {
                    LocalizationLanguage.EN => "Sandstorm",
                    LocalizationLanguage.CN => "沙暴",
                    LocalizationLanguage.RU => "Песчаная буря",
                    LocalizationLanguage.KO => "모래폭풍",
                    _                       => "砂嵐",
                },
                2 => language switch
                {
                    LocalizationLanguage.EN => "Moss Beast",
                    LocalizationLanguage.CN => "苔兽",
                    LocalizationLanguage.RU => "Моховой зверь",
                    LocalizationLanguage.KO => "이끼짐승",
                    _                       => "苔獣",
                },
                3 => language switch
                {
                    LocalizationLanguage.EN => "Glowspore",
                    LocalizationLanguage.CN => "发光菌",
                    LocalizationLanguage.RU => "Светящийся гриб",
                    LocalizationLanguage.KO => "발광균",
                    _                       => "発光菌",
                },
                4 => language switch
                {
                    LocalizationLanguage.EN => "Unregistered Lifesign",
                    LocalizationLanguage.CN => "未登记的生命反应",
                    LocalizationLanguage.RU => "Незарегистрированный биосигнал",
                    LocalizationLanguage.KO => "미등록 생명 반응",
                    _                       => "未登録の生命反応",
                },
                5 => language switch
                {
                    LocalizationLanguage.EN => "Sentinel",
                    LocalizationLanguage.CN => "卫士",
                    LocalizationLanguage.RU => "Страж",
                    LocalizationLanguage.KO => "위사",
                    _                       => "衛士",
                },
                6 => language switch
                {
                    LocalizationLanguage.EN => "Burster",
                    LocalizationLanguage.CN => "自毁体",
                    LocalizationLanguage.RU => "Самоподрывник",
                    LocalizationLanguage.KO => "자괴종",
                    _                       => "自壊種",
                },
                7 => language switch
                {
                    LocalizationLanguage.EN => "Mirror Shell",
                    LocalizationLanguage.CN => "反射壳",
                    LocalizationLanguage.RU => "Зеркальный панцирь",
                    LocalizationLanguage.KO => "반사각",
                    _                       => "反射殻",
                },
                8 => language switch
                {
                    LocalizationLanguage.EN => "Leecher",
                    LocalizationLanguage.CN => "吸夺体",
                    LocalizationLanguage.RU => "Поглотитель",
                    LocalizationLanguage.KO => "흡탈체",
                    _                       => "吸奪体",
                },
                _ => "???",
            };
        }

        /// <summary>
        /// 区画に入ったときの「開拓記録」。
        /// ⚠️ 最後の 1 行だけ、事務的な口調のまま内容が変わる。訳すときも説明を足さないこと。
        /// </summary>
        public static string FloorFlavor(int floor, LocalizationLanguage language)
        {
            // ⚠️ 周の中での位置で選ぶこと。区画番号そのままだと 2 周目以降が
            //    すべて default（未登録の生命反応）に落ち、ぬしの居ない区画でも
            //    ぬしの文面が出る。
            return GalaxyPioneerContent.GetFloorInLoop(floor) switch
            {
                1 => language switch
                {
                    LocalizationLanguage.EN => "LOG: Surface stable. No obstacles to operations.",
                    LocalizationLanguage.CN => "记录：地表稳定。不影响作业开始。",
                    LocalizationLanguage.RU => "ЖУРНАЛ: Поверхность стабильна. Помех для работ нет.",
                    LocalizationLanguage.KO => "기록: 지표 안정. 작업 개시에 지장 없음.",
                    _                       => "記録：地表は安定。作業開始に支障なし。",
                },
                2 => language switch
                {
                    LocalizationLanguage.EN => "LOG: Resource signatures detected. Progress is good.",
                    LocalizationLanguage.CN => "记录：检测到资源反应。进展顺利。",
                    LocalizationLanguage.RU => "ЖУРНАЛ: Обнаружены ресурсы. Всё идёт по плану.",
                    LocalizationLanguage.KO => "기록: 자원 반응 확인. 순조롭게 진행 중.",
                    _                       => "記録：資源反応あり。順調に進んでいます。",
                },
                3 => language switch
                {
                    LocalizationLanguage.EN => "LOG: Weather somewhat rough. Proceeding as planned.",
                    LocalizationLanguage.CN => "记录：气象略有恶化。按计划继续。",
                    LocalizationLanguage.RU => "ЖУРНАЛ: Погода портится. Продолжаем по плану.",
                    LocalizationLanguage.KO => "기록: 기상이 다소 거칠어짐. 예정대로 속행.",
                    _                       => "記録：気象がやや荒れています。予定どおり続行。",
                },
                4 => language switch
                {
                    LocalizationLanguage.EN => "LOG: A sound from deep in the sector. Presumed equipment echo.",
                    LocalizationLanguage.CN => "记录：区块深处传来声响。推测为设备回声。",
                    LocalizationLanguage.RU => "ЖУРНАЛ: Звук из глубины сектора. Вероятно, эхо оборудования.",
                    LocalizationLanguage.KO => "기록: 구획 안쪽에서 소리. 설비 반향으로 추정.",
                    _                       => "記録：区画の奥から音。設備の反響と思われます。",
                },
                _ => language switch
                {
                    LocalizationLanguage.EN => "LOG: Unregistered lifesign. Remove it as per the manual.",
                    LocalizationLanguage.CN => "记录：未登记的生命反应。请依手册予以排除。",
                    LocalizationLanguage.RU => "ЖУРНАЛ: Незарегистрированный биосигнал. Устранить по инструкции.",
                    LocalizationLanguage.KO => "기록: 미등록 생명 반응. 지침에 따라 배제할 것.",
                    _                       => "記録：未登録の生命反応。手順書に従い、排除してください。",
                },
            };
        }

        // ---- ログ ----

        /// <summary>
        /// ログ 1 行を自分の言語で組み立てる。
        /// <paramref name="memberNames"/> は状態と一緒に届いた隊員名（範囲外は「?」になる）。
        /// </summary>
        public static string FormatLog(in PioneerLogEntry entry, string[] memberNames, LocalizationLanguage language)
        {
            string actor = ResolveMemberName(entry.MemberIndex, memberNames);
            string target = ResolveMemberName(entry.TargetMember, memberNames);
            string enemy = GalaxyPioneerContent.IsValidEnemyKind(entry.EnemyKind)
                ? EnemyName(entry.EnemyKind, language)
                : "???";

            switch ((PioneerLogCode)entry.Code)
            {
                case PioneerLogCode.MemberAttack:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} strikes! {enemy} takes {entry.Amount} damage.",
                        LocalizationLanguage.CN => $"{actor} 发动攻击！对 {enemy} 造成 {entry.Amount} 点伤害。",
                        LocalizationLanguage.RU => $"{actor} наносит удар! {enemy} получает {entry.Amount} урона.",
                        LocalizationLanguage.KO => $"{actor}의 공격! {enemy}에게 {entry.Amount}의 피해.",
                        _                       => $"{actor} のこうげき！ {enemy} に {entry.Amount} のダメージ。",
                    };

                case PioneerLogCode.MemberSkill:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} unleashes SWEEP! {entry.Amount} damage in total.",
                        LocalizationLanguage.CN => $"{actor} 释放扫荡波！合计造成 {entry.Amount} 点伤害。",
                        LocalizationLanguage.RU => $"{actor} применяет ЗАЧИСТКУ! Всего {entry.Amount} урона.",
                        LocalizationLanguage.KO => $"{actor}이(가) 소탕파를 발동! 합계 {entry.Amount}의 피해.",
                        _                       => $"{actor} は掃討波を放った！ 合計 {entry.Amount} のダメージ。",
                    };

                case PioneerLogCode.MemberSkillFailed:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} lacks energy and strikes normally.",
                        LocalizationLanguage.CN => $"{actor} 能量不足，改为普通攻击。",
                        LocalizationLanguage.RU => $"{actor}: не хватает энергии — обычный удар.",
                        LocalizationLanguage.KO => $"{actor}은(는) 에너지가 부족해 일반 공격을 했다.",
                        _                       => $"{actor} はエネルギーが足りず、通常のこうげきをした。",
                    };

                case PioneerLogCode.MemberGuard:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} takes cover.",
                        LocalizationLanguage.CN => $"{actor} 进行掩蔽。",
                        LocalizationLanguage.RU => $"{actor} уходит в укрытие.",
                        LocalizationLanguage.KO => $"{actor}은(는) 차폐를 취했다.",
                        _                       => $"{actor} はしゃへいをとった。",
                    };

                case PioneerLogCode.MemberRest:
                    if (entry.MemberIndex == entry.TargetMember)
                    {
                        return language switch
                        {
                            LocalizationLanguage.EN => $"{actor} resupplies. HP +{entry.Amount}.",
                            LocalizationLanguage.CN => $"{actor} 进行补给。HP 回复 {entry.Amount}。",
                            LocalizationLanguage.RU => $"{actor} пополняет запасы. HP +{entry.Amount}.",
                            LocalizationLanguage.KO => $"{actor}은(는) 보급했다. HP {entry.Amount} 회복.",
                            _                       => $"{actor} はほきゅうをした。HP が {entry.Amount} 回復。",
                        };
                    }
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} resupplies {target}. HP +{entry.Amount}.",
                        LocalizationLanguage.CN => $"{actor} 为 {target} 补给。HP 回复 {entry.Amount}。",
                        LocalizationLanguage.RU => $"{actor} снабжает {target}. HP +{entry.Amount}.",
                        LocalizationLanguage.KO => $"{actor}이(가) {target}에게 보급했다. HP {entry.Amount} 회복.",
                        _                       => $"{actor} は {target} にほきゅうした。HP が {entry.Amount} 回復。",
                    };

                case PioneerLogCode.MemberRevive:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} brings {target} back on their feet! HP {entry.Amount}.",
                        LocalizationLanguage.CN => $"{actor} 扶起了 {target}！HP {entry.Amount}。",
                        LocalizationLanguage.RU => $"{actor} поднимает {target} на ноги! HP {entry.Amount}.",
                        LocalizationLanguage.KO => $"{actor}이(가) {target}을(를) 일으켰다! HP {entry.Amount}.",
                        _                       => $"{actor} は {target} を立て直した！ HP {entry.Amount}。",
                    };

                case PioneerLogCode.EnemyDown:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} has been cleared.",
                        LocalizationLanguage.CN => $"已排除 {enemy}。",
                        // ⚠️ ロシア語では敵の名前に性の一致がかかる述語を使わないこと。
                        //    「устранён」は男性形で、Каменная глыба と Песчаная буря は女性名詞なので
                        //    5 体中 2 体で崩れる。性の決まった語（цель は女性）を主語に立てて逃がす。
                        LocalizationLanguage.RU => $"Цель устранена: {enemy}.",
                        LocalizationLanguage.KO => $"{enemy}을(를) 배제했다.",
                        _                       => $"{enemy} を排除した。",
                    };

                case PioneerLogCode.EnemyAttack:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} attacks! {target} takes {entry.Amount} damage.",
                        LocalizationLanguage.CN => $"{enemy} 发动攻击！{target} 受到 {entry.Amount} 点伤害。",
                        LocalizationLanguage.RU => $"{enemy} атакует! {target} получает {entry.Amount} урона.",
                        LocalizationLanguage.KO => $"{enemy}의 공격! {target}에게 {entry.Amount}의 피해.",
                        _                       => $"{enemy} のこうげき！ {target} に {entry.Amount} のダメージ。",
                    };

                case PioneerLogCode.EnemyCharge:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} is charging up...",
                        LocalizationLanguage.CN => $"{enemy} 正在蓄力……",
                        LocalizationLanguage.RU => $"{enemy} накапливает силу...",
                        LocalizationLanguage.KO => $"{enemy}이(가) 힘을 모으고 있다…",
                        _                       => $"{enemy} は力を溜めている…",
                    };

                case PioneerLogCode.EnemyHeavy:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} slams down! {target} takes {entry.Amount} damage!",
                        LocalizationLanguage.CN => $"{enemy} 猛然砸下！{target} 受到 {entry.Amount} 点伤害！",
                        LocalizationLanguage.RU => $"{enemy} обрушивается! {target} получает {entry.Amount} урона!",
                        LocalizationLanguage.KO => $"{enemy}의 강타! {target}에게 {entry.Amount}의 피해!",
                        _                       => $"{enemy} の強打！ {target} に {entry.Amount} のダメージ！",
                    };

                case PioneerLogCode.EnemySweep:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} sweeps the whole team! About {entry.Amount} damage each.",
                        LocalizationLanguage.CN => $"{enemy} 席卷全队！每人约 {entry.Amount} 点伤害。",
                        LocalizationLanguage.RU => $"{enemy} накрывает весь отряд! Около {entry.Amount} урона каждому.",
                        LocalizationLanguage.KO => $"{enemy}이(가) 대 전체를 휩쓸었다! 각각 약 {entry.Amount}의 피해.",
                        _                       => $"{enemy} が隊全体を薙いだ！ 各自におよそ {entry.Amount} のダメージ。",
                    };

                case PioneerLogCode.EnemyMend:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} is mended. HP +{entry.Amount}.",
                        LocalizationLanguage.CN => $"{enemy} 得到治疗。HP 回复 {entry.Amount}。",
                        // ⚠️ RU: 「восстановлен」（過去受動の短語尾）は男性形なので、女性名詞の敵で崩れる。
                        //    ただし<b>現在形の動詞は性で活用しない</b>ので、現在形の再帰動詞にすれば
                        //    それだけで直る。名詞に逃がすと、他の敵のログが全部「{enemy} が〜する」の
                        //    主語先頭なのにここだけ語順が変わってしまう。
                        LocalizationLanguage.RU => $"{enemy} восстанавливается. HP +{entry.Amount}.",
                        // ⚠️ KO: 「回復」を落とさないこと。他の 4 言語も、同じ画面の補給のログ
                        //    （MemberRest）も「HP {N} 회복」と増加を明示している。
                        LocalizationLanguage.KO => $"{enemy}이(가) 회복되었다. HP {entry.Amount} 회복.",
                        _                       => $"{enemy} が癒された。HP が {entry.Amount} 回復。",
                    };

                case PioneerLogCode.EnemyWeaken:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} dims {target}'s output for {entry.Amount} turns.",
                        LocalizationLanguage.CN => $"{enemy} 使 {target} 的输出下降 {entry.Amount} 回合。",
                        // ⚠️ RU: 「на {N} хода」と書かないこと。ход は数で語形が変わり、
                        //    その形が正しいのは 2〜4 のときだけである。いまは WEAKEN_TURNS が 2 なので
                        //    たまたま合っているが、定数を 1 や 5 にすると無言で崩れる。
                        //    数字を項目名の後ろに置く形なら、どの数でも正しい。
                        LocalizationLanguage.RU => $"{enemy} ослабляет {target}. Ходов: {entry.Amount}.",
                        LocalizationLanguage.KO => $"{enemy}이(가) {target}의 위력을 {entry.Amount}턴 동안 떨어뜨렸다.",
                        _                       => $"{enemy} の光が {target} を鈍らせた（{entry.Amount} ターン）。",
                    };

                case PioneerLogCode.WeakenExpired:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{target} shakes off the dimming.",
                        LocalizationLanguage.CN => $"{target} 摆脱了弱化。",
                        LocalizationLanguage.RU => $"{target} стряхивает ослабление.",
                        LocalizationLanguage.KO => $"{target}의 약화가 풀렸다.",
                        _                       => $"{target} の鈍りが解けた。",
                    };

                case PioneerLogCode.MemberDown:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{target} is out of action.",
                        LocalizationLanguage.CN => $"{target} 失去行动能力。",
                        LocalizationLanguage.RU => $"{target} выбывает из строя.",
                        LocalizationLanguage.KO => $"{target}은(는) 행동 불능이 되었다.",
                        _                       => $"{target} は行動不能になった。",
                    };

                case PioneerLogCode.FloorEnter:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"Entered Sector {entry.Amount}.",
                        LocalizationLanguage.CN => $"进入第 {entry.Amount} 区。",
                        LocalizationLanguage.RU => $"Вход в сектор {entry.Amount}.",
                        LocalizationLanguage.KO => $"제 {entry.Amount} 구획에 진입했다.",
                        _                       => $"第 {entry.Amount} 区画に入った。",
                    };

                case PioneerLogCode.FloorClear:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"Sector {entry.Amount} development complete.",
                        LocalizationLanguage.CN => $"第 {entry.Amount} 区开拓完成。",
                        LocalizationLanguage.RU => $"Сектор {entry.Amount} освоен.",
                        LocalizationLanguage.KO => $"제 {entry.Amount} 구획 정비 완료.",
                        _                       => $"第 {entry.Amount} 区画の整備が完了した。",
                    };

                case PioneerLogCode.EnemyIntentFizzled:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} loses its mark and does nothing.",
                        LocalizationLanguage.CN => $"{enemy} 失去了目标，无事发生。",
                        LocalizationLanguage.RU => $"{enemy} теряет цель и бездействует.",
                        LocalizationLanguage.KO => $"{enemy}이(가) 대상을 잃고 아무것도 하지 못했다.",
                        _                       => $"{enemy} は相手を見失い、空振りした。",
                    };

                case PioneerLogCode.EnrageBegan:
                    return language switch
                    {
                        LocalizationLanguage.EN => "Conditions in this sector are worsening. Do not linger.",
                        LocalizationLanguage.CN => "本区环境正在恶化。不宜久留。",
                        LocalizationLanguage.RU => "Условия в секторе ухудшаются. Не задерживайтесь.",
                        LocalizationLanguage.KO => "이 구획의 환경이 나빠지고 있다. 오래 머물면 위험하다.",
                        _                       => "区画の環境が悪化してきた。長居は危険だ。",
                    };

                case PioneerLogCode.EnvironmentAdapted:
                {
                    // Amount = 硬化の段数 × 100 + 毒性の段数（PioneerLogCode の注記）
                    int hardening = entry.Amount / 100;
                    int toxicity = entry.Amount % 100;
                    return language switch
                    {
                        LocalizationLanguage.EN => $"The environment adapted to the operator (HARDEN +{hardening}, TOXIC +{toxicity}).",
                        LocalizationLanguage.CN => $"环境已适应操纵者（硬化 +{hardening}・毒性 +{toxicity}）。",
                        LocalizationLanguage.RU => $"Среда приспособилась к оператору (броня +{hardening}, яд +{toxicity}).",
                        LocalizationLanguage.KO => $"환경이 조종자에게 적응했다 (경화 +{hardening}・독성 +{toxicity}).",
                        _                       => $"環境が操縦者に適応した（硬化 +{hardening}・毒性 +{toxicity}）。",
                    };
                }

                case PioneerLogCode.FloorTimeout:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"Sector {entry.Amount} became untenable. The team pulled out.",
                        LocalizationLanguage.CN => $"第 {entry.Amount} 区已无法坚持。队伍撤离了。",
                        LocalizationLanguage.RU => $"Сектор {entry.Amount} стал непригоден. Отряд эвакуировался.",
                        LocalizationLanguage.KO => $"제 {entry.Amount} 구획을 버틸 수 없게 되었다. 대는 철수했다.",
                        _                       => $"第 {entry.Amount} 区画に耐えられなくなり、隊は引き上げた。",
                    };

                // ⚠️ Victory は周回制にしてから発行されない（PioneerLogCode の注記）。
                //    値を動かさないため残してあるので、こちらも消さないこと。
                case PioneerLogCode.Victory:
                    return language switch
                    {
                        LocalizationLanguage.EN => "All sectors developed!",
                        LocalizationLanguage.CN => "全区开拓完成！",
                        LocalizationLanguage.RU => "Все секторы освоены!",
                        LocalizationLanguage.KO => "전 구획 정비 완료!",
                        _                       => "全区画の整備を完了した！",
                    };

                case PioneerLogCode.EnemyCovered:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} covered for the others!",
                        LocalizationLanguage.CN => $"{enemy} 挡下了攻击！",
                        LocalizationLanguage.RU => $"{enemy} прикрывает остальных!",
                        LocalizationLanguage.KO => $"{enemy}이(가) 공격을 대신 받았다!",
                        _                       => $"{enemy} が攻撃を引き受けた！",
                    };

                case PioneerLogCode.EnemyReflect:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} reflected it! {target} takes {entry.Amount}.",
                        LocalizationLanguage.CN => $"{enemy} 反射了攻击！{target} 受到 {entry.Amount} 点伤害。",
                        LocalizationLanguage.RU => $"{enemy} отражает удар! {target} получает {entry.Amount}.",
                        LocalizationLanguage.KO => $"{enemy}이(가) 공격을 반사했다! {target}에게 {entry.Amount}의 피해.",
                        _                       => $"{enemy} が攻撃を跳ね返した！ {target} に {entry.Amount} のダメージ。",
                    };

                case PioneerLogCode.EnemyDrain:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} drained EN from {target}. EN -{entry.Amount}.",
                        LocalizationLanguage.CN => $"{enemy} 夺走了 {target} 的 EN。EN -{entry.Amount}。",
                        LocalizationLanguage.RU => $"{enemy} отбирает EN у {target}. EN -{entry.Amount}.",
                        LocalizationLanguage.KO => $"{enemy}이(가) {target}의 EN을 빼앗았다. EN -{entry.Amount}.",
                        _                       => $"{enemy} が {target} の EN を奪った。EN -{entry.Amount}。",
                    };

                case PioneerLogCode.EnemyBurst:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{enemy} self-destructed! {entry.Amount} to everyone!",
                        LocalizationLanguage.CN => $"{enemy} 自毁了！全体受到 {entry.Amount} 点伤害！",
                        LocalizationLanguage.RU => $"{enemy} самоподрывается! По {entry.Amount} каждому!",
                        LocalizationLanguage.KO => $"{enemy}이(가) 자괴했다! 전원에게 {entry.Amount}의 피해!",
                        _                       => $"{enemy} が自壊した！ 全員に {entry.Amount} のダメージ！",
                    };

                // ⚠️ 強化の名前は Amount から引く（entry.Amount が PioneerUpgrade の値）。
                //    ホスト側で文字列にして送らないこと（参加者の言語がそれぞれ違う）。
                case PioneerLogCode.UpgradeGained:
                {
                    string upgrade = GalaxyPioneerContent.IsValidUpgrade(entry.Amount)
                        ? UpgradeName((PioneerUpgrade)entry.Amount, language)
                        : "???";

                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} installed {upgrade}.",
                        LocalizationLanguage.CN => $"{actor} 加装了「{upgrade}」。",
                        LocalizationLanguage.RU => $"{actor} устанавливает: {upgrade}.",
                        LocalizationLanguage.KO => $"{actor}은(는) 「{upgrade}」을(를) 장착했다.",
                        _                       => $"{actor} は「{upgrade}」を組み込んだ。",
                    };
                }

                case PioneerLogCode.MemberLifeSteal:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} absorbed {entry.Amount} HP.",
                        LocalizationLanguage.CN => $"{actor} 吸收了 {entry.Amount} 点 HP。",
                        LocalizationLanguage.RU => $"{actor} поглощает {entry.Amount} HP.",
                        LocalizationLanguage.KO => $"{actor}은(는) HP를 {entry.Amount} 흡수했다.",
                        _                       => $"{actor} は HP を {entry.Amount} 吸収した。",
                    };

                case PioneerLogCode.Returned:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"Records from sector {entry.Amount} brought home.",
                        LocalizationLanguage.CN => $"带回了第 {entry.Amount} 区的记录。",
                        LocalizationLanguage.RU => $"Данные из сектора {entry.Amount} доставлены.",
                        LocalizationLanguage.KO => $"제 {entry.Amount} 구획까지의 기록을 가지고 돌아왔다.",
                        _                       => $"第 {entry.Amount} 区画までの記録を持ち帰った。",
                    };

                case PioneerLogCode.Defeat:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"Contact lost at sector {entry.Amount}...",
                        LocalizationLanguage.CN => $"在第 {entry.Amount} 区失去了联络……",
                        LocalizationLanguage.RU => $"Связь с отрядом потеряна в секторе {entry.Amount}...",
                        LocalizationLanguage.KO => $"제 {entry.Amount} 구획에서 연락이 끊겼다…",
                        _                       => $"第 {entry.Amount} 区画で隊との連絡が途絶えた…",
                    };

                case PioneerLogCode.Joined:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} joined the team.",
                        LocalizationLanguage.CN => $"{actor} 加入了队伍。",
                        LocalizationLanguage.RU => $"{actor} присоединяется к отряду.",
                        LocalizationLanguage.KO => $"{actor}이(가) 대에 합류했다.",
                        _                       => $"{actor} が隊に加わった。",
                    };

                case PioneerLogCode.Left:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} left the team.",
                        LocalizationLanguage.CN => $"{actor} 离开了队伍。",
                        LocalizationLanguage.RU => $"{actor} покидает отряд.",
                        LocalizationLanguage.KO => $"{actor}이(가) 대를 떠났다.",
                        _                       => $"{actor} が隊を離れた。",
                    };

                case PioneerLogCode.LevelUp:
                    return language switch
                    {
                        LocalizationLanguage.EN => $"{actor} is promoted to rank {entry.Amount}.",
                        LocalizationLanguage.CN => $"{actor} 晋升到等级 {entry.Amount}。",
                        // ⚠️ RU: 「повышен」（過去受動の短語尾）は男性形だが、ここに入るのは
                        //    プレイヤーの表示名で性が分からない。現在形の動詞は性で活用しないので、
                        //    現在形の再帰動詞にする。名詞だけの「新しい階級は N」にすると、
                        //    他の 4 言語が持っている「上がった」という変化の向きが RU だけ消える。
                        LocalizationLanguage.RU => $"{actor} повышается до ранга {entry.Amount}.",
                        LocalizationLanguage.KO => $"{actor}의 등급이 {entry.Amount}(으)로 올랐다.",
                        _                       => $"{actor} の階級が {entry.Amount} に上がった。",
                    };

                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// 隊員名を引く。
        /// ⚠️ 受け取った番号をそのまま添字に使わないこと。ログと状態が 1 通ずれて届く可能性を
        ///    完全には潰せないので、範囲外は「?」に落として描画を止めない。
        /// </summary>
        private static string ResolveMemberName(int index, string[] memberNames)
        {
            if (memberNames == null || index < 0 || index >= memberNames.Length) return "?";
            return string.IsNullOrEmpty(memberNames[index]) ? "?" : memberNames[index];
        }
    }
}
