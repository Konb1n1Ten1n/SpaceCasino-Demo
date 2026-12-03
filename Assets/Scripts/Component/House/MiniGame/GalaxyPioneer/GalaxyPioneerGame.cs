using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using SpaceCasino.Network;
using Steamworks;
using TextImport;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// 家の筐体（<see cref="HouseArcadeCabinet"/>）に載せる「銀河開拓記」。
    /// 筐体のゲーム選択メニューから選ばれると <see cref="OnOpened"/> で画面が出る。
    ///
    /// 進行の権威は 1 か所にしかない。ソロなら自分、マルチならホストである
    /// （<see cref="IsAuthority"/>）。権威側だけが <see cref="GalaxyPioneerBattle"/> を回し、
    /// 出来上がった状態をまるごと配る。ゲストは受け取って描くだけで、盤面を一切計算しない。
    ///
    /// ⚠️ ソロとマルチで別の道を作らないこと。ソロは「自分がホストを兼ねている」だけとして
    ///    扱い、配信の宛先が Rpc か自分自身かだけを <see cref="PublishState"/> で分ける。
    /// </summary>
    public sealed class GalaxyPioneerGame : HouseMiniGameBase
    {
        /// <summary>
        /// ゲームの識別子。
        /// ⚠️ セーブのハイスコアがこの値で引かれる。絶対に変えないこと。
        /// </summary>
        public const int GAME_ID = 1;

        [Header("トロフィー")]
        [Tooltip("スコア到達で配るトロフィーの一覧。未設定でも遊べるが、何も配られない")]
        [SerializeField] private HouseMiniGameTrophySO m_Trophies;

        [Header("画面の背景")]
        [Tooltip("画面の奥に敷くパララックス背景。遠い層から順に並べる。未設定なら背景なし")]
        [SerializeField] private Texture2D[] m_BackgroundLayers;

        public override int GameId => GAME_ID;

        /// <summary>画面の奥に敷く背景の層（遠い順）。無ければ null か空。</summary>
        public Texture2D[] BackgroundLayers => m_BackgroundLayers;

        public override string GetTitle(LocalizationLanguage language) => GalaxyPioneerText.Title(language);

        public override string GetSummary(LocalizationLanguage language) => GalaxyPioneerText.Summary(language);

        /// <summary>
        /// 権威を持っているか。ソロ（未接続）なら常に自分、マルチならホストだけ。
        /// </summary>
        private static bool IsAuthority => !HouseMiniGameNetworkSync.Active || NetworkServer.active;

        /// <summary>自分の SteamID。隊員の識別子。</summary>
        private static ulong LocalSteamId => NetworkSteamId.Local;

        /// <summary>権威側だけが持つ盤面。誰も居なくなったら捨てる。</summary>
        private GalaxyPioneerBattle m_Battle;

        /// <summary>いま描くべき状態。全員が持つ。</summary>
        private GalaxyPioneerState m_State;

        private bool m_HasState;

        /// <summary>直前に届いた状態の段階。結果の記録を 1 回だけにするために覚える。</summary>
        private PioneerPhase m_LastPhase = PioneerPhase.Recruiting;

        private GalaxyPioneerUI m_UI;

        // ------------------------------------------------------------------
        // 生死
        // ------------------------------------------------------------------

        protected override void Awake()
        {
            base.Awake();
            m_LastPhase = PioneerPhase.Recruiting;
        }

        private void OnEnable()
        {
            // ⚠️ ホストが落ちたらゲスト側は結果を永久に待つことになる。必ず畳む。
            MultiplayerSession.OnSessionEnded += HandleSessionEnded;
        }

        private void OnDisable()
        {
            MultiplayerSession.OnSessionEnded -= HandleSessionEnded;
        }

        private void HandleSessionEnded(MultiplayerDisconnectReason reason, bool wasGuest)
        {
            // ⚠️ 盤面も捨てること。残したままだと、次にソロで開いたときに
            //    セッション中の隊員が並んだ状態から始まる。
            CancelRequestRemoteState();
            m_Battle = null;
            m_HasState = false;
            m_LastPhase = PioneerPhase.Recruiting;

            if (IsOpen) HouseMiniGameHost.Close();
        }

        // ------------------------------------------------------------------
        // 画面の開閉
        // ------------------------------------------------------------------

        protected internal override void OnOpened()
        {
            m_UI = GalaxyPioneerUI.Create(this);

            if (IsAuthority)
            {
                ServerEnsureBattle();

                // 募集中なら自動で加わる。戦闘中に開いた人は観戦になる。
                if (m_Battle.Phase == PioneerPhase.Recruiting)
                    m_Battle.TryJoin(LocalSteamId, ResolveLocalDisplayName());

                PublishState();
                return;
            }

            HouseMiniGameNetworkSync sync = HouseMiniGameNetworkSync.Instance;
            if (sync == null) return;

            // ⚠️ 先に状態を要求すること。参加の結果だけを待つと、戦闘中に開いた観戦者へ
            //    何も届かず、真っさらな画面のまま固まる。
            //    ⚠️ 1 回投げて終わりにしないこと。TargetRpc を取りこぼしたときに
            //       「読み込み中」のまま永久に固まり、通信異常か仕様か区別が付かない。
            BeginRequestRemoteState();
            sync.SubmitJoin(TerminalId, ResolveLocalDisplayName());
        }

        /// <summary>
        /// カメラが寄り切るまでの間、画面の操作を止める（<see cref="HouseMiniGameHost"/> が呼ぶ）。
        /// </summary>
        protected internal override void SetInteractable(bool interactable)
        {
            m_UI?.SetInteractable(interactable);
        }

        protected internal override void OnClosed()
        {
            CancelRequestRemoteState();

            if (m_UI != null)
            {
                m_UI.Dispose();
                m_UI = null;
            }

            if (IsAuthority)
            {
                if (m_Battle != null)
                {
                    m_Battle.Leave(LocalSteamId);
                    PublishState();
                    AbandonBattleIfEmpty();
                }
                return;
            }

            HouseMiniGameNetworkSync.Instance?.SubmitLeave(TerminalId);

            // ⚠️ ゲストは手元の盤面を捨てること。捨てないと、次に開いたときに
            //    離脱前の古い戦況が一瞬描かれてから正しい状態に上書きされる。
            //    権威を持つ側（ソロ・ホスト）は自分の盤面がそのまま正なので捨てない。
            m_HasState = false;
        }

        // ------------------------------------------------------------------
        // 画面からの操作（自分の意思を、権威側へ伝えるだけ）
        // ------------------------------------------------------------------

        public void RequestJoin()
        {
            if (IsAuthority)
            {
                if (!ServerHandleJoin(LocalSteamId, ResolveLocalDisplayName())) RepublishToSelf();
                return;
            }
            HouseMiniGameNetworkSync.Instance?.SubmitJoin(TerminalId, ResolveLocalDisplayName());
        }

        public void RequestStart()
        {
            if (IsAuthority)
            {
                if (!ServerHandleStart(LocalSteamId)) RepublishToSelf();
                return;
            }
            HouseMiniGameNetworkSync.Instance?.SubmitStart(TerminalId);
        }

        /// <param name="target">
        /// 対象の番号。対象を取らないコマンドでは無視されるので -1 でよい。
        /// </param>
        public void RequestCommand(PioneerCommand command, int target = -1)
        {
            if (IsAuthority)
            {
                // ⚠️ 受理されなかったら自分の画面を戻すこと。画面は送った時点でボタンを
                //    落としているので、戻さないと自分だけ何も選べなくなる。
                if (!ServerHandleCommand(LocalSteamId, (int)command, target)) RepublishToSelf();
                return;
            }
            HouseMiniGameNetworkSync.Instance?.SubmitCommand(TerminalId, (int)command, target);
        }

        /// <summary>
        /// いまの盤面を自分にだけ描き直させる。受理されなかったときの戻し用で、
        /// ゲスト側の <c>HouseMiniGameNetworkSync.ServerAnswerRejection</c> に当たる。
        ///
        /// ⚠️ 配信ではないので他の参加者には何も届かない。
        /// ⚠️ 盤面が無ければ何も戻らない。そこは <c>GalaxyPioneerUI.WatchSubmitAsync</c> の
        ///    5 秒の見張りが受け持つ。
        /// </summary>
        private void RepublishToSelf()
        {
            if (m_Battle == null) return;
            ApplyRemoteState(m_Battle.BuildState());
        }

        public void RequestPlayAgain()
        {
            if (IsAuthority)
            {
                if (!ServerHandlePlayAgain(LocalSteamId)) RepublishToSelf();
                return;
            }
            HouseMiniGameNetworkSync.Instance?.SubmitPlayAgain(TerminalId);
        }

        // ------------------------------------------------------------------
        // 権威側の処理
        // ------------------------------------------------------------------

        protected internal override bool ServerHandleJoin(ulong steamId, string displayName)
        {
            if (!IsAuthority) return false;
            if (!IsUsableSteamId(steamId)) return false;

            ServerEnsureBattle();

            // 戦闘中に開いた人はここで断られる。断りが送り主にだけ返るので、
            // 観戦者はそのまま「いまの戦況」を受け取って見物に入れる。
            if (!m_Battle.TryJoin(steamId, displayName)) return false;

            PublishState();
            return true;
        }

        /// <summary>
        /// 隊員の識別子として使える SteamID か。
        ///
        /// ⚠️ セッション中の 0 は必ず弾くこと。<see cref="NetworkSteamId.OfConnection"/> は
        ///    ホスト自身で Steam 未初期化のとき、また相手の <c>address</c> が SteamID として
        ///    読めないとき（Steam を通さない接続）に 0 を返す。0 が 2 人出ると
        ///    <see cref="GalaxyPioneerBattle"/> は同一人物として扱い、2 人目は無言で
        ///    参加できないか、相手の隊員を動かせてしまう。
        /// ⚠️ ソロ（未接続）では 0 のままでよい。隊員は 1 人しかいないので衝突しない。
        /// </summary>
        private static bool IsUsableSteamId(ulong steamId)
        {
            if (steamId != 0) return true;
            if (!HouseMiniGameNetworkSync.Active) return true;

            Debug.LogWarning(
                "[GalaxyPioneer] SteamID を解決できなかったため参加を断りました。" +
                "Steam が初期化されていないか、Steam を通さない接続です。");
            return false;
        }

        protected internal override void ServerHandleLeave(ulong steamId)
        {
            if (!IsAuthority || m_Battle == null) return;
            if (!m_Battle.HasMember(steamId)) return;

            m_Battle.Leave(steamId);
            PublishState();
            AbandonBattleIfEmpty();
        }

        protected internal override bool ServerHandleStart(ulong steamId)
        {
            if (!IsAuthority || m_Battle == null) return false;

            // ⚠️ 隊に居る人だけが開始できる。観戦者に押させると、参加していない人の都合で
            //    募集が締め切られる。
            if (!m_Battle.HasMember(steamId)) return false;

            if (!m_Battle.TryStart(UnityEngine.Random.Range(int.MinValue, int.MaxValue))) return false;

            PublishState();
            return true;
        }

        protected internal override bool ServerHandleCommand(ulong steamId, int command, int target)
        {
            if (!IsAuthority || m_Battle == null) return false;

            // コマンドと対象の妥当性は GalaxyPioneerBattle.SubmitCommand が確かめる。
            // ⚠️ 戻り値は「受理したか」であって「ターンが解決したか」ではない。
            //    受理した時点で必ず配ること。そうしないと、最後の 1 人が選ぶまで
            //    「その人が選び終えた」が誰の画面にも出ない。
            //
            // ⚠️ 受理したときだけ全員へ配ること。受理しなかったときに配ると、
            //    隊員 1 人が無効なコマンドを連打するだけで、全員分のフル配信を
            //    好きなだけ起こせる（送信は Command なので UI を通さず叩ける）。
            //
            // ⚠️ 受理しなかったときは、送り主にだけ送り直すのが呼び出し側の仕事である
            //    （ゲストなら HouseMiniGameNetworkSync.ServerAnswerRejection、
            //      権威側なら RequestCommand の RepublishToSelf）。ゲストは送った瞬間に
            //    ボタンを落として返事を待つので、そこを飛ばすと、そのゲストだけ選び直せず
            //    全員の手番がそのターンで止まる。受理されなかった状態には自分のコマンドが
            //    入っていないので、受け取った側は自然に「選び直せる」画面へ戻る。
            //    （踏む例：補給の相手が、送信してからホストに届くまでの間に離脱した）
            //
            // ⚠️ ただし「送り主には必ず返る」わけではない。盤面そのものが無い
            //    （m_Battle == null）ときは下の早期 return と同じ理由で送り直しも空振りし、
            //    筐体が登録簿から消えていれば呼び出しはここまで届かない。最後の受け皿は
            //    GalaxyPioneerUI.WatchSubmitAsync の 5 秒の見張りであり、ここでの送り直しは
            //    その 5 秒を待たせないための短絡である。見張りを外さないこと。
            if (!m_Battle.SubmitCommand(steamId, (PioneerCommand)command, target)) return false;

            PublishState();
            return true;
        }

        protected internal override bool ServerHandlePlayAgain(ulong steamId)
        {
            if (!IsAuthority || m_Battle == null) return false;
            if (!m_Battle.HasMember(steamId)) return false;
            if (!m_Battle.ResetToRecruiting()) return false;

            PublishState();
            return true;
        }

        protected internal override void ServerHandleDisconnect(ulong steamId)
        {
            if (!IsAuthority || m_Battle == null) return;
            if (!m_Battle.HasMember(steamId)) return;

            m_Battle.Leave(steamId);
            PublishState();
            AbandonBattleIfEmpty();
        }

        protected internal override void ServerSendStateTo(int connectionId)
        {
            if (!IsAuthority || m_Battle == null) return;

            HouseMiniGameNetworkSync sync = HouseMiniGameNetworkSync.Instance;
            if (sync == null) return;

            sync.SendGalaxyPioneerStateTo(connectionId, TerminalId, m_Battle.BuildState());
        }

        private void ServerEnsureBattle()
        {
            m_Battle ??= new GalaxyPioneerBattle();
        }

        // ------------------------------------------------------------------
        // ゲストが最初の状態を受け取るまで
        // ------------------------------------------------------------------

        /// <summary>状態を送り直してもらう回数。</summary>
        private const int STATE_REQUEST_ATTEMPTS = 3;

        /// <summary>送り直しの間隔（秒）。</summary>
        private const float STATE_REQUEST_INTERVAL_SECONDS = 1.2f;

        /// <summary>ゲストが最初の状態を待っているあいだの様子。</summary>
        public enum RemoteStateWait
        {
            /// <summary>待っていない（届いている、または自分が権威）</summary>
            None = 0,

            /// <summary>要求して返事を待っている</summary>
            Waiting = 1,

            /// <summary>何度か要求しても届かなかった</summary>
            Failed = 2
        }

        /// <summary>いまの待ち状況。画面の案内文の出し分けに使う。</summary>
        public RemoteStateWait WaitState { get; private set; }

        private CancellationTokenSource m_StateRequestCts;

        private void BeginRequestRemoteState()
        {
            CancelRequestRemoteState();

            m_StateRequestCts = CancellationTokenSource.CreateLinkedTokenSource(
                this.GetCancellationTokenOnDestroy());

            RequestRemoteStateAsync(m_StateRequestCts.Token).Forget();
        }

        private void CancelRequestRemoteState()
        {
            if (m_StateRequestCts == null) return;

            m_StateRequestCts.Cancel();
            m_StateRequestCts.Dispose();
            m_StateRequestCts = null;

            WaitState = RemoteStateWait.None;
        }

        private async UniTaskVoid RequestRemoteStateAsync(CancellationToken token)
        {
            SetWaitState(m_HasState ? RemoteStateWait.None : RemoteStateWait.Waiting);

            try
            {
                for (int attempt = 0; attempt < STATE_REQUEST_ATTEMPTS; attempt++)
                {
                    HouseMiniGameNetworkSync.Instance?.RequestState(TerminalId);

                    await UniTask.Delay(
                        TimeSpan.FromSeconds(STATE_REQUEST_INTERVAL_SECONDS),
                        cancellationToken: token);

                    if (m_HasState)
                    {
                        SetWaitState(RemoteStateWait.None);
                        return;
                    }
                }

                // ⚠️ 諦めたことを画面に出すこと。黙って待ち続けると、通信が切れているのか
                //    ホストがまだ何もしていないのかを、遊んでいる側から区別できない。
                SetWaitState(RemoteStateWait.Failed);
            }
            catch (OperationCanceledException)
            {
            }
        }

        private void SetWaitState(RemoteStateWait next)
        {
            if (WaitState == next) return;

            WaitState = next;
            if (!m_HasState) m_UI?.RenderWaiting(next);
        }

        /// <summary>
        /// 誰も居なくなった盤面を捨てる。次に開いた人は真っさらから始められる。
        /// ⚠️ 配信のあとに呼ぶこと。先に捨てると「最後に抜けた」という状態が誰にも届かない。
        /// </summary>
        private void AbandonBattleIfEmpty()
        {
            if (m_Battle == null) return;
            if (m_Battle.PresentMemberCount > 0) return;

            m_Battle = null;
        }

        /// <summary>
        /// いまの盤面を配る。マルチなら全員へ、ソロなら自分自身へ。
        /// ⚠️ ホスト（server かつ client）では Rpc が自分にも返るので、ここで二重に
        ///    <see cref="ApplyRemoteState"/> を呼ばないこと。
        /// </summary>
        private void PublishState()
        {
            if (m_Battle == null) return;

            GalaxyPioneerState state = m_Battle.BuildState();

            HouseMiniGameNetworkSync sync = HouseMiniGameNetworkSync.Instance;
            if (HouseMiniGameNetworkSync.Active && NetworkServer.active && sync != null)
            {
                sync.BroadcastGalaxyPioneerState(TerminalId, state);
                return;
            }

            ApplyRemoteState(state);
        }

        // ------------------------------------------------------------------
        // 受け取り側
        // ------------------------------------------------------------------

        /// <summary>
        /// 配られた状態を反映する。マルチでは全クライアントで呼ばれる
        /// （画面を開いていない人も含む）。
        /// </summary>
        public void ApplyRemoteState(GalaxyPioneerState state)
        {
            m_State = state;
            m_HasState = true;

            // 届いたので「読み込み中」は畳む
            WaitState = RemoteStateWait.None;

            var current = (PioneerPhase)state.Phase;

            // ⚠️ 記録は「結果へ移った瞬間」に 1 回だけ。結果画面のあいだ届く状態のたびに
            //    走らせると、同じ点で何度もトロフィーの判定が走る。
            //    段階の変わり目を見るのは m_LastPhase 一本にすること（判定を 2 つ持つと、
            //    片方だけ更新し忘れたときに黙って二重記録になる）。
            bool justFinished = current == PioneerPhase.Result && m_LastPhase != PioneerPhase.Result;

            m_LastPhase = current;

            if (justFinished) CommitLocalResult(state);

            m_UI?.Render(state);
        }

        /// <summary>
        /// 自分の結果を自分のセーブへ書く。
        /// ⚠️ 各自のクライアントで、自分の分だけ行うこと。ホストがゲストの分まで
        ///    書こうとしてもゲストのセーブはそこに無い。
        /// </summary>
        private void CommitLocalResult(in GalaxyPioneerState state)
        {
            // 隊に居なかった人（観戦者・途中で抜けた人）には何も残さない
            if (!IsLocalMemberPresent(state)) return;

            HouseMiniGameTrophyService.Outcome outcome =
                HouseMiniGameTrophyService.Commit(GameId, state.Score, m_Trophies);

            m_UI?.ShowOutcome(outcome);
        }

        /// <summary>自分がその状態の隊に席を持っているか。</summary>
        public static bool IsLocalMemberPresent(in GalaxyPioneerState state)
        {
            if (state.MemberSteamIds == null || state.MemberPresent == null) return false;

            ulong local = LocalSteamId;
            int count = Mathf.Min(state.MemberSteamIds.Length, state.MemberPresent.Length);

            for (int i = 0; i < count; i++)
            {
                if (state.MemberPresent[i] && state.MemberSteamIds[i] == local) return true;
            }
            return false;
        }

        /// <summary>自分の隊員番号。居なければ -1。</summary>
        public static int FindLocalMemberIndex(in GalaxyPioneerState state)
        {
            if (state.MemberSteamIds == null || state.MemberPresent == null) return -1;

            ulong local = LocalSteamId;
            int count = Mathf.Min(state.MemberSteamIds.Length, state.MemberPresent.Length);

            for (int i = 0; i < count; i++)
            {
                if (state.MemberPresent[i] && state.MemberSteamIds[i] == local) return i;
            }
            return -1;
        }

        /// <summary>いま描くべき状態。まだ何も届いていなければ false。</summary>
        public bool TryGetState(out GalaxyPioneerState state)
        {
            state = m_State;
            return m_HasState;
        }

        /// <summary>
        /// 自分の表示名。ネームプレート（<see cref="NetworkPlayerAvatar"/>）と同じ出どころにする。
        ///
        /// ⚠️ Steam が初期化されていない環境（Editor でのソロ確認など）では "Player" になる。
        ///    実機のソロでは Steam 名が入る。
        /// </summary>
        private static string ResolveLocalDisplayName()
        {
            ulong id = LocalSteamId;

            if (LocalNetConfig.IsLocalMode) return LocalNetConfig.GetLocalDisplayName(id);

            if (SteamBootstrap.Initialized && id != 0)
            {
                string persona = SteamFriends.GetFriendPersonaName(new CSteamID(id));
                if (!string.IsNullOrWhiteSpace(persona)) return persona;
            }

            return "Player";
        }
    }
}
