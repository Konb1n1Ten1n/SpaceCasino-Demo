using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>席の占有者種別</summary>
    public enum TableSeatOccupant : byte
    {
        None = 0,        // 空席（ゲーム側がNPCで埋めてよい）
        LocalOrRemotePlayer = 1, // 実プレイヤー
        NpcTakenOver = 2, // 切断したプレイヤーの席をNPCが引き継いだ
    }

    /// <summary>
    /// 着席要求の結果。要求した本人にだけ TargetRpc で返る。
    /// ⚠️ 断る理由をここまで運ぶこと。理由を捨てて「席が付かない」だけを見ていると、
    ///    要求側は一定時間待ってから諦めるしかなく、待ち時間ぶん操作が固まったうえ
    ///    「なぜ座れないのか」を一切案内できない。
    /// </summary>
    public enum TableSeatClaimResult : byte
    {
        /// <summary>
        /// 応答が返らなかった・その他の理由。
        /// ⚠️ 0 は必ずこれにすること。判定を行う <see cref="CasinoTableSession"/> のメソッドには
        ///    <c>[Server]</c> が付いており、Mirror の weaver はサーバーでないときに
        ///    <c>default(T)</c> を返す IL を差し込む。0 を Seated にすると
        ///    「判定できなかった＝着席成功」になり、席が無いのに着席演出へ進む。
        /// </summary>
        Unavailable = 0,

        /// <summary>着席できた（既に着席していた場合を含む）</summary>
        Seated = 1,

        /// <summary>要求したプレイヤーが別の卓に着席中</summary>
        OtherTableActive = 2,

        /// <summary>この卓はラウンド進行中</summary>
        RoundInProgress = 3,

        /// <summary>この卓は着席者全員がベット確定済みで、次のラウンド待ち</summary>
        BetsClosed = 4,

        /// <summary>この卓は満席</summary>
        TableFull = 5,

        /// <summary>ホストがこの卓に着席していないため進行を回せない</summary>
        HostNotSeated = 6,
    }

    /// <summary>席1つ分の同期状態。SyncListで全クライアントへ配布される</summary>
    public struct TableSeatState
    {
        public TableSeatOccupant Occupant;
        public ulong SteamId;       // Occupant==Player のときのみ有効
        public string DisplayName;  // 〃
        public bool Ready;          // 待機ロビーで本人が準備完了にしたか（席0オーナーは常に無視）

        /// <summary>
        /// このラウンドのベット確定をホストが受理済みか（ルーレットの「Ready」）。
        /// ⚠️ 上の <see cref="Ready"/> とは別物。あちらは卓に入るまでの待機ロビー用で、
        ///    ラウンドが始まる前に一度だけ使う。こちらはラウンドごとに立って落ちる。
        /// </summary>
        public bool BetConfirmed;
        public int OrbitSeatId;
    }

    /// <summary>ゲーム進行を決定づける値1件。Sequenceはホストが採番する</summary>
    public struct TableDecision
    {
        public int Sequence;
        public int SeatIndex;   // 席に紐付かない決定（親抽選・山札等）は -1
        public int DecisionType; // 各ゲームが定義するenumのint値
        public long[] Payload;
    }

    /// <summary>物理演出ストリームの1フレーム分</summary>
    public struct TableStreamFrame
    {
        public int StreamId;
        public Vector3[] Positions;
        public Quaternion[] Rotations;
    }

    /// <summary>
    /// カジノ卓1台分のネットワークセッション。
    /// 卓のルートGameObject（NetworkIdentity付きシーンオブジェクト）に付ける。
    /// ソロプレイ（セッション未接続）時は IsNetworkTable=false となり、各ゲームは従来処理を行う。
    /// </summary>
    public partial class CasinoTableSession : NetworkBehaviour
    {
        [SerializeField, Min(1), Tooltip("この卓のプレイヤー着席可能数（チンチロ=4等、ゲーム側と一致させる）")]
        int m_SeatCount = 4;

        [SerializeField, Min(1f), Tooltip("リモートプレイヤーの入力待ちタイムアウト（秒）。超過でNPC代行")]
        float m_RemoteDecisionTimeoutSeconds = 30f;

        [SerializeField, Tooltip("物理演出ストリームの送信間隔（秒）。0.05 = 20Hz")]
        float m_StreamSendInterval = 0.05f;

        readonly SyncList<TableSeatState> m_Seats = new SyncList<TableSeatState>();

        [SyncVar(hook = nameof(OnRoundInProgressChanged))]
        bool m_RoundInProgress;

        // 卓オーナーが「今すぐ開始」を押して待機ロビーを閉じたか。全ゲームのロビー離脱合図。
        [SyncVar(hook = nameof(OnGameStartedChanged))]
        bool m_GameStarted;

        // ---- 決定ストリーム（全クライアント共通の受信キュー） ----
        // key: (SeatIndex, DecisionType) ごとの到着順キュー。Reliableチャンネルなので順序は保証される
        readonly Dictionary<(int seat, int type), Queue<long[]>> m_DecisionQueues =
            new Dictionary<(int, int), Queue<long[]>>();
        int m_NextSequence;

        // ---- サーバー側: リモート入力の待ち受け ----
        // key: (SeatIndex, DecisionType) → 受信したCommandペイロードを渡すTCS
        // ⚠️ 待ち受けが張られる前に届いた入力は「捨てる」のが本クラスの契約。
        // 保管して後から拾わせてはいけない。同じ (席, 種別) は1セッション中に何度も待たれるため
        // （チンチロの再戦・振り直し、ポーカーの各ベッティングラウンド等）、余分な1件が残ると
        // 以降ずっと1つ前倒しで消費され、自己修復しない。
        // ルーレットの確定送信はこの「捨てられる」前提で再送ループを組んでいる
        // （RouletteCtrl.RunServerBetConfirmationWatcherAsync）。
        // 同時提出で取りこぼす側（チップ申告・再戦投票）は、ホストが待つ前に全席分の
        // 待ち受けをまとめて張ることでゲーム側が解決すること。
        readonly Dictionary<(int seat, int type), UniTaskCompletionSource<long[]>> m_PendingRemoteInputs =
            new Dictionary<(int, int), UniTaskCompletionSource<long[]>>();

        // ---- Transformストリーム ----

        /// <summary>ホスト側の配信1本分。送信間隔はストリームごとに変えられる。</summary>
        sealed class ServerStreamState
        {
            public Transform[] Targets;
            public float SendInterval;
            public float Timer;
        }

        /// <summary>
        /// ゲスト側の受信1本分。受け取った姿勢へ次の受信までかけて寄せる。
        /// ⚠️ 受信値をそのまま代入するとカクつく。20〜50Hz の受信を60fpsの描画へ
        ///    そのまま流すと、同じ姿勢が2フレーム続いたり1フレーム飛んだりするため。
        /// </summary>
        sealed class ClientStreamState
        {
            public Transform[] Targets;
            public Vector3[] FromPositions;
            public Quaternion[] FromRotations;
            public Vector3[] ToPositions;
            public Quaternion[] ToRotations;
            public float Elapsed;
            public float Duration;
            public float LastArrivalTime;
            public bool HasTarget;

            /// <summary>
            /// 直近のフレームで実際に値が入った要素数。
            /// ⚠️ 補間はここまでで打ち切ること。受信フレームの要素数が登録数より少ないとき、
            ///    埋まっていない要素を混ぜると原点へ吸い寄せ、回転が不正な値になる。
            /// </summary>
            public int ValidCount;
        }

        /// <summary>補間区間の下限秒数。受信が固まったときに一気に飛ばさないための下限。</summary>
        const float MIN_STREAM_INTERPOLATION_SECONDS = 0.01f;

        /// <summary>補間区間の上限秒数。取りこぼしで間隔が空いたときに緩慢にならないための上限。</summary>
        const float MAX_STREAM_INTERPOLATION_SECONDS = 0.2f;

        readonly Dictionary<int, ServerStreamState> m_ServerStreamTargets = new Dictionary<int, ServerStreamState>();
        readonly Dictionary<int, ClientStreamState> m_ClientStreams = new Dictionary<int, ClientStreamState>();

        /// <summary>席の占有状態が変わったときに全クライアントで発火する</summary>
        public event Action OnSeatsChanged;

        /// <summary>プレイヤー切断により席がNPC引き継ぎになったときに全クライアントで発火する（引数=席index, 退出者の表示名）</summary>
        public event Action<int, string> OnSeatAbandoned;

        /// <summary>ラウンド進行状態が変わったときに全クライアントで発火する</summary>
        public event Action<bool> OnRoundStateChanged;

        /// <summary>卓オーナーがラウンドを開始（ロビーを閉じた）ときに全クライアントで発火する</summary>
        public event Action<bool> OnGameStartedChanged_Event;

        /// <summary>セッション終了によりネットワークラウンドが中断されたときに全クライアントで発火する</summary>
        public event Action OnNetworkRoundAborted;

        public int SeatCount => m_SeatCount;
        public bool RoundInProgress => m_RoundInProgress;
        public bool GameStarted => m_GameStarted;

        /// <summary>マルチプレイの卓として動作中か。falseなら各ゲームは完全に従来のソロ処理を行うこと</summary>
        public bool IsNetworkTable => MultiplayerSession.IsActive && netIdentity != null && (isServer || isClient);

        /// <summary>ローカルプレイヤーが座っている席index。未着席は -1</summary>
        public int LocalSeatIndex
        {
            get
            {
                ulong mySteamId = NetworkSteamId.Local;
                if (mySteamId == 0) return -1;
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer &&
                        m_Seats[i].SteamId == mySteamId)
                        return i;
                }
                return -1;
            }
        }

        public TableSeatState GetSeat(int index)
        {
            return (index >= 0 && index < m_Seats.Count) ? m_Seats[index] : default;
        }

        /// <summary>実プレイヤーが1人以上着席しているか</summary>
        public bool HasAnySeatedPlayer
        {
            get
            {
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer)
                        return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 切断したプレイヤーの席をNPCが引き継いだままの席が1つでもあるか。
        /// ⚠️ <see cref="HasAnySeatedPlayer"/> はこれを数えない。数えないからこそ、
        ///    引き継ぎ席が残った卓は「他卓を巻き添えにせず、自分だけが満席で断り続ける」
        ///    という分かりにくい壊れ方をする。
        /// </summary>
        public bool HasAnyTakenOverSeat
        {
            get
            {
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (m_Seats[i].Occupant == TableSeatOccupant.NpcTakenOver)
                        return true;
                }
                return false;
            }
        }

        /// <summary>
        /// 卓オーナー（開始ボタンとサブゲーム選択の権利を持つ席）のindex。着席者が居なければ -1。
        ///
        /// 「席0」固定にしてはいけない。席0の人がロビーで抜けると、残った着席者は誰も
        /// 開始できず、ロビーから抜ける以外に何もできない卓になる。
        /// 常に「最も若い着席中の実プレイヤー」をオーナーとみなし、席0が空いたら繰り上げる。
        /// </summary>
        public int OwnerSeatIndex
        {
            get
            {
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer)
                        return i;
                }
                return -1;
            }
        }

        /// <summary>ローカルプレイヤーが卓オーナーか</summary>
        public bool IsLocalSeatOwner
        {
            get
            {
                int local = LocalSeatIndex;
                return local >= 0 && local == OwnerSeatIndex;
            }
        }

        /// <summary>
        /// 着席している実プレイヤーが全員このラウンドのベットを確定したか
        /// （クライアント/サーバー双方で評価可）。
        /// ⚠️ 1人も着席していないときは false。「全員確定」を開始条件に使う側で、
        ///    無人の卓が勝手に回り始めないようにするため。
        /// </summary>
        public bool AllSeatedBetConfirmed
        {
            get
            {
                bool anySeated = false;
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (m_Seats[i].Occupant != TableSeatOccupant.LocalOrRemotePlayer) continue;
                    if (!m_Seats[i].BetConfirmed) return false;
                    anySeated = true;
                }
                return anySeated;
            }
        }

        /// <summary>[ホスト] 指定席のベット確定状態を設定する。</summary>
        [Server]
        public void ServerSetSeatBetConfirmed(int seatIndex, bool confirmed)
        {
            if (seatIndex < 0 || seatIndex >= m_Seats.Count) return;

            TableSeatState seat = m_Seats[seatIndex];
            if (seat.BetConfirmed == confirmed) return;

            seat.BetConfirmed = confirmed;
            m_Seats[seatIndex] = seat;
        }

        /// <summary>[ホスト] 全席のベット確定状態を落とす（ラウンドの区切りで呼ぶ）。</summary>
        [Server]
        public void ServerClearAllBetConfirmed()
        {
            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (!m_Seats[i].BetConfirmed) continue;

                TableSeatState seat = m_Seats[i];
                seat.BetConfirmed = false;
                m_Seats[i] = seat;
            }
        }

        /// <summary>オーナー以外の着席実プレイヤーが全員 Ready か（クライアント/サーバー双方で評価可）。
        /// 他に着席者が居ない場合は true（オーナー1人なら即開始可）。</summary>
        public bool AllOtherSeatedReady
        {
            get
            {
                int owner = OwnerSeatIndex;
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (i == owner) continue;
                    if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer && !m_Seats[i].Ready)
                        return false;
                }
                return true;
            }
        }

        void Awake()
        {
            // シーン起動時点ですでにサーバーなら先行初期化する。
            // ソロ起動ではMirror未接続のため、SyncListへ書き込まない。
            if (NetworkServer.active)
                InitializeSeats();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            InitializeSeats();
            StartDetachedAuthority();
        }

        [Server]
        void InitializeSeats()
        {
            while (m_Seats.Count < m_SeatCount)
                m_Seats.Add(default);
            while (m_Seats.Count > m_SeatCount)
                m_Seats.RemoveAt(m_Seats.Count - 1);
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            m_Seats.OnChange += OnSeatListChanged;
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            m_Seats.OnChange -= OnSeatListChanged;

            bool wasInRound = m_RoundInProgress;
            m_DecisionQueues.Clear();
            m_ClientStreams.Clear();
            InvalidateDetachedInputRequests();

            // 応答を待っている着席要求を必ず解く。放置するとタイムアウトまで
            // インタラクトが戻らない（セッションが切れた後なので応答は永久に来ない）。
            m_PendingSeatClaim?.TrySetResult(TableSeatClaimResult.Unavailable);
            m_PendingSeatClaim = null;

            if (wasInRound)
                OnNetworkRoundAborted?.Invoke();
        }

        public override void OnStopServer()
        {
            bool wasInRound = m_RoundInProgress;
            StopDetachedAuthority();
            base.OnStopServer();

            // ホストのセッション終了: 卓状態を完全に初期化してソロ運用へ戻す
            for (int i = 0; i < m_Seats.Count; i++)
                m_Seats[i] = default;
            m_RoundInProgress = false;
            m_GameStarted = false;
            m_SubGameType = 0;
            m_SubGameParam = 0;
            m_ServerOwnerActionRequested = false;
            m_ServerOwnerNextPhaseRequested = false;
            m_ServerAbandonedSince = -1f;
            m_ServerFlowDriverAlive = false;
            m_PendingRemoteInputs.Clear();
            m_ServerStreamTargets.Clear();

            if (wasInRound)
                OnNetworkRoundAborted?.Invoke();
        }

        void OnSeatListChanged(SyncList<TableSeatState>.Operation op, int index, TableSeatState item)
        {
            OnSeatsChanged?.Invoke();
        }

        void OnRoundInProgressChanged(bool oldValue, bool newValue)
        {
            OnRoundStateChanged?.Invoke(newValue);
        }

        void OnGameStartedChanged(bool oldValue, bool newValue)
        {
            OnGameStartedChanged_Event?.Invoke(newValue);
        }

        // ================= 着席・離席 =================

        /// <summary>
        /// ログ・足跡に出す卓の識別子。
        /// ⚠️ <c>name</c> だけでは足りない。16卓ぶんの CasinoTableSession が同じ
        ///    GameObject に載っているため、どれも同じ名前になり
        ///    「どの卓が塞がったのか」が記録から一切分からなくなる。
        /// </summary>
        string TableLogId => $"{name}#{ComponentIndex}";

        /// <summary>着席要求の応答を待つ上限秒数。ホストの応答が落ちたときの保険。</summary>
        const float SEAT_CLAIM_TIMEOUT_SECONDS = 5f;

        /// <summary>着席が席リスト（SyncList）へ反映されるのを待つ上限秒数。</summary>
        const float SEAT_SYNC_WAIT_SECONDS = 3f;

        /// <summary>いま応答を待っている着席要求。無ければ null。</summary>
        UniTaskCompletionSource<TableSeatClaimResult> m_PendingSeatClaim;

        /// <summary>待ち受け中の着席要求の識別子。応答の取り違えを防ぐ。</summary>
        int m_PendingSeatClaimId;

        /// <summary>次に払い出す着席要求の識別子。</summary>
        int m_NextSeatClaimId = 1;

        /// <summary>
        /// 着席を要求し、ホストの可否判定が返るまで待つ。ゲーム側はこれだけを呼ぶこと。
        /// ⚠️ 「一定時間待って席が付かなければ拒否」で判定してはいけない。断られたことは
        ///    ホストが即座に返してくるので、待ち時間はネットワーク往復ぶんで足りる。
        /// </summary>
        public async UniTask<TableSeatClaimResult> RequestSeatAsync(CancellationToken token)
        {
            if (LocalSeatIndex >= 0)
            {
                m_LocalDecisionConsumerActive = true;
                return TableSeatClaimResult.Seated;
            }
            m_DecisionQueues.Clear();
            InvalidateDetachedInputRequests();

            // ⚠️ 前の要求が残っていたら畳んでから張り直す。放置すると古い待ちが
            //    次の応答を横取りし、片方が永久に戻らなくなる。
            m_PendingSeatClaim?.TrySetResult(TableSeatClaimResult.Unavailable);
            var tcs = new UniTaskCompletionSource<TableSeatClaimResult>();
            int claimId = m_NextSeatClaimId++;
            m_PendingSeatClaim = tcs;
            m_PendingSeatClaimId = claimId;

            // ⚠️ 卓の識別子はここで文字列にしておくこと。最後の finally は破棄の途中でも走り、
            //    そこで name（UnityEngine.Object のプロパティ）を読むと破棄済みなら
            //    MissingReferenceException が飛ぶ。finally から出た例外は中断の
            //    OperationCanceledException を置き換えるため、握り潰されるはずの中断が
            //    エラーログとして残り、切断調査の邪魔になる。
            string tableLogId = TableLogId;

            TableSeatClaimResult result = TableSeatClaimResult.Unavailable;
            string outcome = "中断";
            try
            {
                try
                {
                    // ⚠️ 送信は待ち受けを張った後で行うこと。ホスト自身の Command はキューに積まれ、
                    //    同じフレームの中で処理されて応答が返るため、逆順だと取りこぼす。
                    CmdRequestSeat(claimId);

                    // ⚠️ 時間切れは timeScale に左右されない時計で測ること。このプロジェクトは
                    //    ModelUICameraCtrl が毎フレーム Time.timeScale を書き換えるため、
                    //    既定の DelayType.DeltaTime だと 0 のあいだ時間切れが永久に来ない。
                    result = await tcs.Task
                        .AttachExternalCancellation(token)
                        .Timeout(TimeSpan.FromSeconds(SEAT_CLAIM_TIMEOUT_SECONDS), DelayType.UnscaledDeltaTime);
                    outcome = result.ToString();
                }
                catch (TimeoutException)
                {
                    result = TableSeatClaimResult.Unavailable;
                    outcome = "応答なし";
                }
                finally
                {
                    if (m_PendingSeatClaim == tcs)
                    {
                        m_PendingSeatClaim = null;
                        m_PendingSeatClaimId = 0;
                    }
                }

                // ⚠️ ここは必ず通ること。分岐の中に入れてはいけない。
                //    応答は Mirror の受信ループの中で返ってきており、UniTask は継続を
                //    インラインで再開する。1度 PlayerLoop へ抜けないと、この後に続く
                //    着席演出・カメラ操作・UI表示・別 Command の送信が丸ごと受信ループの
                //    内側で走る。ホストは要求を処理した時点で席が入っているため、
                //    下の反映待ちに任せると1度も抜けない。
                await UniTask.Yield(PlayerLoopTiming.Update, token);

                // ⚠️ 席の SyncList 差分は TargetRpc より後のメッセージで届く。つまり
                //    Seated と返された直後の LocalSeatIndex は、ゲストではまだ -1 である。
                //    呼び出し側は席番号を前提に演出を組む（席0へ丸める・自席の離席要求を出す）ので、
                //    席が実際に入るまで待ってから返すこと。
                if (result == TableSeatClaimResult.Seated)
                {
                    float deadline = Time.unscaledTime + SEAT_SYNC_WAIT_SECONDS;
                    while (LocalSeatIndex < 0 && Time.unscaledTime < deadline)
                        await UniTask.Yield(PlayerLoopTiming.Update, token);

                    if (LocalSeatIndex < 0)
                    {
                        // 席が入らないまま成功として返すと、呼び出し側は席番号 -1 のまま進む。
                        ReleaseSeatIfPossiblyHeld(claimId);
                        result = TableSeatClaimResult.Unavailable;
                        outcome = "反映なし";
                    }

                    m_LocalDecisionConsumerActive = result == TableSeatClaimResult.Seated;
                    return result;
                }

                // 応答が取れなかっただけで、ホスト側では着席済みかもしれない。
                if (result == TableSeatClaimResult.Unavailable)
                    ReleaseSeatIfPossiblyHeld(claimId);

                return result;
            }
            catch (OperationCanceledException)
            {
                // 破棄・離脱で中断した。ホスト側にだけ席が残らないよう返してから畳む。
                // ⚠️ 断られたと分かっている結果（満席・他卓使用中・ホスト未着席）では送らないこと。
                //    席を取っていないのが確実なうえ、空振りの離席要求でも無人卓の
                //    ロビー状態（開始フラグ・サブゲーム選択）まで初期化してしまう。
                if (result == TableSeatClaimResult.Seated || result == TableSeatClaimResult.Unavailable)
                    ReleaseSeatIfPossiblyHeld(claimId);
                throw;
            }
            finally
            {
                // 中断で抜けた場合もここを通す。一番追いたいのがその経路のため
                SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(
                    $"[卓] 着席要求 卓={tableLogId} 結果={outcome}");
            }
        }

        /// <summary>
        /// 席を取れたか確信が持てないまま抜けるときの後始末。
        ///
        /// ⚠️ 自分より新しい着席要求が1つでも払い出されていたら送ってはいけない。サーバーは
        ///    接続ごとに到着順で処理するので、離席が後着になって
        ///    「新しい要求が獲得した席」を消してしまう。クライアントは着席中・
        ///    サーバーは空席という食い違いが残り、以後その席からの入力が全部弾かれる。
        ///    判定は保留中かどうかではなく採番の世代で行うこと。新しい要求が先に決着して
        ///    いると保留は既に空に戻っており、「新しい要求は無い」と誤って読んでしまう。
        /// ⚠️ セッションが終わっている場合も送らないこと。Mirror が
        ///    「Command ... without an active client.」を LogError で出すため、
        ///    切断のたびにフィードバックのエラー枠が1件汚れる（切断調査の邪魔になる）。
        /// </summary>
        void ReleaseSeatIfPossiblyHeld(int claimId)
        {
            if (m_NextSeatClaimId != claimId + 1) return;
            if (!IsNetworkTable) return;

            CmdLeaveSeat();
        }

        /// <summary>ローカルプレイヤーの着席を要求する（結果は TargetSeatClaimResult で本人へ返る）</summary>
        [Command(requiresAuthority = false)]
        public void CmdRequestSeat(int claimId, NetworkConnectionToClient sender = null)
        {
            // ⚠️ 席を取る前に判定すること。現行の Mirror では Command の sender は必ず入るが、
            //    万一 null で来た場合、ResolveSteamId(null) はホストの SteamID を返すので
            //    「ホストを黙って着席させたうえで応答も返さない」という最悪の形になる。
            //    そうなると誰も返せない席が残り、「同時にアクティブな卓は1卓」の制約で全卓が塞がる。
            if (sender == null)
            {
                Debug.LogError($"[CasinoTableSession] 着席要求の送信元が取れませんでした（{TableLogId}）");
                return;
            }

            TableSeatClaimResult result = ServerTryTakeSeat(sender);
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(
                $"[卓] 着席要求を処理 卓={TableLogId} connId={sender.connectionId} 結果={result}");

            TargetSeatClaimResult(sender, claimId, result);
        }

        /// <summary>[ホスト] 着席の可否を判定し、可能なら席へ着ける。断る場合は理由を返す。</summary>
        [Server]
        TableSeatClaimResult ServerTryTakeSeat(NetworkConnectionToClient sender)
        {
            ulong steamId = ResolveSteamId(sender);
            if (steamId == 0) return TableSeatClaimResult.Unavailable;
            if (PlanetNetworkSync.HasCasinoSoloSeat(steamId)) return TableSeatClaimResult.OtherTableActive;

            // 既に着席済みなら何もしない
            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer && m_Seats[i].SteamId == steamId)
                    return TableSeatClaimResult.Seated;
            }

            // ラウンド進行中は着席不可（次ラウンド待ち。ゲーム側UIで案内する）
            if (m_RoundInProgress) return TableSeatClaimResult.RoundInProgress;

            // ⚠️ 着席者全員が確定し終えた卓にも入れない。ここで入れると「全員確定」が崩れ、
            //    開始待ちだった全員が新しい人の確定を待たされる（確定済みは離席しづらいため
            //    悪意が無くても卓が止まる）。次のラウンドから入ってもらう。
            if (AllSeatedBetConfirmed) return TableSeatClaimResult.BetsClosed;

            // 同じプレイヤーの重複着席だけを拒否する。他のプレイヤーの別卓利用は許可する。
            foreach (CasinoTableSession other in FindObjectsByType<CasinoTableSession>(
                FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                if (other == this) continue;
                for (int seat = 0; seat < other.m_Seats.Count; seat++)
                    if (other.m_Seats[seat].Occupant == TableSeatOccupant.LocalOrRemotePlayer &&
                        other.m_Seats[seat].SteamId == steamId)
                        return TableSeatClaimResult.OtherTableActive;
            }

            // ⚠️ ホスト側にこの卓を回す進行フローが無いなら、座らせても誰も進められない。
            //    PlayCard・チンチロの進行はホスト自身のインタラクトから始まるため、
            //    ホストが座っていない卓ではゲストがラウンド開始を永久に待つことになる。
            //    PlayCard はさらに悪く、ServerAfterGameSelect が立てたラウンドを誰も
            //    終わらせられないまま離席することになり、席が NpcTakenOver で埋まって
            //    その卓が二度と使えなくなる（これが「1卓だけ永久に使用中」の作られ方）。
            //    要求者がホスト自身なら、この着席でホストが座るので判定しない。
            if (!m_ServerFlowDriverAlive && steamId != NetworkSteamId.Local && !IsHostSeated)
                return TableSeatClaimResult.HostNotSeated;

            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (m_Seats[i].Occupant == TableSeatOccupant.None)
                {
                    m_Seats[i] = new TableSeatState
                    {
                        Occupant = TableSeatOccupant.LocalOrRemotePlayer,
                        SteamId = steamId,
                        DisplayName = ResolveDisplayName(steamId),
                        OrbitSeatId = m_OrbitTable ? ++m_NextOrbitSeatId : 0,
                    };
                    return TableSeatClaimResult.Seated;
                }
            }

            return TableSeatClaimResult.TableFull;
        }

        [TargetRpc]
        void TargetSeatClaimResult(NetworkConnectionToClient target, int claimId, TableSeatClaimResult result)
        {
            // ⚠️ 識別子で突き合わせること。時間切れで畳んだ後に遅れて届いた応答が、
            //    次の要求の待ち受けを解いてしまうのを防ぐ。
            if (m_PendingSeatClaim == null || m_PendingSeatClaimId != claimId) return;

            m_PendingSeatClaim.TrySetResult(result);
        }

        /// <summary>[要求元のみ] 卓の要求を断った理由を画面に出す。</summary>
        [TargetRpc]
        void TargetTableClaimNotice(NetworkConnectionToClient target, TableSeatClaimResult result)
        {
            CameraManager.Instance?.UICanvasCtrl?.ShowTableSeatClaimFailedNotice(result);
        }

        /// <summary>
        /// ホスト側に「この卓を回せる進行フロー」が生きているか。
        ///
        /// ⚠️ サーバー側だけで持つ。卓の実装ごとに固定の申告ではなく、実際にループが
        ///    生きている間だけ立つ生存フラグにしてある。ループは例外やキャンセルでも
        ///    死ぬので、「このゲームはホスト不在でも回れる」という静的な申告では
        ///    死んだ後の卓へゲストを座らせてしまう。
        /// </summary>
        bool m_ServerFlowDriverAlive;

        /// <summary>
        /// [ゲーム側] ホストが着席していなくてもこの卓を回せる進行フローの生死を申告する。
        /// ルーレットの常時進行ループだけが立てる。PlayCard・チンチロの進行は
        /// ホスト自身のインタラクトから始まるため、これを立てることはない。
        /// </summary>
        public void SetServerFlowAlive(bool alive) => m_ServerFlowDriverAlive = alive;

        /// <summary>[ホスト] ホスト自身がこの卓に着席しているか</summary>
        bool IsHostSeated
        {
            get
            {
                ulong hostSteamId = NetworkSteamId.Local;
                if (hostSteamId == 0) return false;
                for (int i = 0; i < m_Seats.Count; i++)
                {
                    if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer &&
                        m_Seats[i].SteamId == hostSteamId)
                        return true;
                }
                return false;
            }
        }

        /// <summary>ローカルプレイヤーの離席を要求する。ラウンド中はNPC引き継ぎになる</summary>
        [Command(requiresAuthority = false)]
        public void CmdLeaveSeat(NetworkConnectionToClient sender = null)
        {
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(
                $"[卓] 離席要求を処理 卓={TableLogId} connId={sender?.connectionId} ラウンド進行中={m_RoundInProgress}");

            ulong steamId = ResolveSteamId(sender);
            // ラウンド中の離席は切断と同じ扱い（席をNPCへ引き継いで続行する）
            ServerReleaseSeatBySteamId(steamId, becauseDisconnect: m_RoundInProgress);

            if (m_RoundInProgress)
            {
                // 離席者の入力待ちを即座に打ち切る（ServerHandleClientDisconnectと同じ処理）
                ServerAbortPendingInputsForAbandonedSeats();
            }
        }

        /// <summary>
        /// NPC引き継ぎになった席の入力待ちを打ち切る。
        /// ⚠️ 必ずスナップショットを取ってから回すこと。UniTaskの TrySetResult は継続を
        /// インラインで再開するため、待っていた ServerAwaitRemoteInputAsync の finally が
        /// その場で m_PendingRemoteInputs から Remove する。辞書を直接 foreach していると
        /// 列挙中の構造変更で InvalidOperationException になる。
        /// </summary>
        [Server]
        void ServerAbortPendingInputsForAbandonedSeats()
        {
            if (m_PendingRemoteInputs.Count == 0) return;

            var snapshot = new List<KeyValuePair<(int seat, int type), UniTaskCompletionSource<long[]>>>(
                m_PendingRemoteInputs);
            for (int i = 0; i < snapshot.Count; i++)
            {
                int seat = snapshot[i].Key.seat;
                if (seat >= 0 && seat < m_Seats.Count &&
                    m_Seats[seat].Occupant == TableSeatOccupant.NpcTakenOver)
                {
                    if (m_ServerInputReadiness.TryGetValue(snapshot[i].Key, out var ready)) ready.TrySetResult(false);
                    snapshot[i].Value.TrySetResult(null);
                }
            }
        }

        /// <summary>着席プレイヤーが自席の準備状態を設定する。</summary>
        [Command(requiresAuthority = false)]
        public void CmdSetSeatReady(bool ready, NetworkConnectionToClient sender = null)
        {
            ulong steamId = NetworkSteamId.OfConnection(sender);
            if (steamId == 0) return;
            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (m_Seats[i].Occupant == TableSeatOccupant.LocalOrRemotePlayer && m_Seats[i].SteamId == steamId)
                {
                    TableSeatState s = m_Seats[i];
                    if (s.Ready == ready) return;
                    s.Ready = ready;
                    m_Seats[i] = s;
                    return;
                }
            }
        }

        /// <summary>[卓オーナーのみ] 待機ロビーを閉じてラウンド進行を許可する。
        /// 他の着席者が全員 Ready のときだけ受理する。</summary>
        [Command(requiresAuthority = false)]
        public void CmdStartRoundNow(NetworkConnectionToClient sender = null)
        {
            if (m_GameStarted) return;
            ulong steamId = NetworkSteamId.OfConnection(sender);
            if (steamId == 0 || !IsOwnerSteamId(steamId)) return;
            if (!AllOtherSeatedReady)
                return;

            m_GameStarted = true;
        }

        // ---- 卓オーナーの「開始」要求（ルーレットのスピン開始など） ----

        /// <summary>
        /// 卓オーナーが開始ボタンを押したという合図。サーバー側だけで持つ（同期不要）。
        /// ⚠️ 待ち受け（ServerAwaitRemoteInputAsync）は「張られる前に届いた入力は捨てる」契約なので、
        ///    ボタン1回押しの合図には使えない。取りこぼさないようフラグで受ける。
        /// </summary>
        bool m_ServerOwnerActionRequested;

        /// <summary>[卓オーナーのみ] 開始ボタンを押したことをホストへ伝える。</summary>
        [Command(requiresAuthority = false)]
        public void CmdRequestOwnerAction(NetworkConnectionToClient sender = null)
        {
            ulong steamId = NetworkSteamId.OfConnection(sender);
            if (steamId == 0 || !IsOwnerSteamId(steamId)) return;

            m_ServerOwnerActionRequested = true;
        }

        /// <summary>[ホスト] 溜まっているオーナーの開始要求を1件取り出す。無ければ false。</summary>
        [Server]
        public bool ServerConsumeOwnerActionRequest()
        {
            if (!m_ServerOwnerActionRequested) return false;

            m_ServerOwnerActionRequested = false;
            return true;
        }

        /// <summary>[ホスト] 溜まっているオーナーの開始要求を捨てる（待ち始める前に呼ぶ）。</summary>
        [Server]
        public void ServerClearOwnerActionRequest() => m_ServerOwnerActionRequested = false;

        /// <summary>
        /// 卓オーナーが「結果を見終わったので次へ進む」と押したという合図。サーバー側だけで持つ。
        /// ⚠️ <see cref="m_ServerOwnerActionRequested"/> とは別に持つこと。あちらはスピン開始用で、
        ///    1つのフラグを2用途で使い回すと、片方のフェーズで押された分がもう片方で消費されて
        ///    「押していないのに進む／押したのに進まない」が起きる。
        /// </summary>
        bool m_ServerOwnerNextPhaseRequested;

        /// <summary>[卓オーナーのみ] 次のベットフェーズへ進めたいことをホストへ伝える。</summary>
        [Command(requiresAuthority = false)]
        public void CmdRequestOwnerNextPhase(NetworkConnectionToClient sender = null)
        {
            ulong steamId = NetworkSteamId.OfConnection(sender);
            if (steamId == 0 || !IsOwnerSteamId(steamId)) return;

            m_ServerOwnerNextPhaseRequested = true;
        }

        /// <summary>[ホスト] 溜まっているオーナーの「次へ」要求を1件取り出す。無ければ false。</summary>
        [Server]
        public bool ServerConsumeOwnerNextPhaseRequest()
        {
            if (!m_ServerOwnerNextPhaseRequested) return false;

            m_ServerOwnerNextPhaseRequested = false;
            return true;
        }

        /// <summary>[ホスト] 溜まっているオーナーの「次へ」要求を捨てる（待ち始める前に呼ぶ）。</summary>
        [Server]
        public void ServerClearOwnerNextPhaseRequest() => m_ServerOwnerNextPhaseRequested = false;

        /// <summary>[サーバー] 指定SteamIDが現在の卓オーナーか</summary>
        [Server]
        bool IsOwnerSteamId(ulong steamId)
        {
            int owner = OwnerSeatIndex;
            return owner >= 0 && m_Seats[owner].SteamId == steamId;
        }

        [Server]
        void ServerReleaseSeatBySteamId(ulong steamId, bool becauseDisconnect)
        {
            if (steamId == 0) return;
            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (m_Seats[i].Occupant != TableSeatOccupant.LocalOrRemotePlayer || m_Seats[i].SteamId != steamId)
                    continue;

                if (becauseDisconnect && m_RoundInProgress)
                {
                    // ラウンド中の切断: 席をNPC引き継ぎにする（チップはその時点の状態で精算される）
                    string abandonedName = m_Seats[i].DisplayName;
                    m_Seats[i] = new TableSeatState { Occupant = TableSeatOccupant.NpcTakenOver };
                    RpcNotifySeatAbandoned(i, abandonedName, steamId);
                }
                else
                {
                    m_Seats[i] = default;
                }
            }

            ServerResetLobbyIfEmpty();
        }

        [Server]
        void ServerResetLobbyIfEmpty()
        {
            if (HasAnySeatedPlayer) return;
            m_GameStarted = false;

            // サブゲーム選択も戻す。ここで戻さないと、ブラックジャックを選んだ卓は
            // 誰も居なくなった後も IsBlackjackSelected が立ったままになり、
            // 以降その卓は全員に「この卓は使用中です」を返し続ける
            // （解除する ServerClearGameSelection は「ホスト」かつ「ラウンド進行中」の
            //   終了経路でしか呼ばれない）。
            m_SubGameType = 0;
            m_SubGameParam = 0;

            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (m_Seats[i].Ready)
                {
                    TableSeatState s = m_Seats[i];
                    s.Ready = false;
                    m_Seats[i] = s;
                }
            }

            // ラウンドが走っていないのにNPC引き継ぎ席が残っているなら、それは前ラウンドの
            // 後始末漏れ。実プレイヤーが1人も居ない以上、引き継ぎを保つ意味も無い。
            // ⚠️ ラウンド中は消さないこと。進行中のゲームは引き継ぎ席を見て代行を回している。
            if (!m_RoundInProgress)
                ServerClearTakenOverSeats();
        }

        /// <summary>
        /// 無人の卓に前ラウンドの残骸が残っているとみなすまでの猶予秒数。
        ///
        /// ⚠️ 長くしすぎないこと。ラウンドを抱えたまま無人になった卓は、
        ///    「他卓に進行中の卓があれば断る」という制約により<b>全16卓</b>を塞ぐ。
        ///    つまりこの猶予はカジノ全体が使えない時間そのものになる。
        /// ⚠️ かといって数フレームにもできない。生きている進行ループは自分で打ち切って
        ///    後始末する（ルーレットの abort 条件はこの監視の発火条件と同一なので、
        ///    最後の1人が抜けた次のフレームでスピンを打ち切り、ボールを戻して
        ///    ServerEndRound まで1秒未満で到達する）。ここへ割り込むと、後始末の途中で
        ///    着席が再開し、次に座った人が飛んだままのボール位置を初期位置として焼き付ける。
        ///    生きたループなら1秒で終わる後始末に対し、20 秒あれば十分な余裕がある。
        /// </summary>
        const float ABANDONED_TABLE_RESET_GRACE_SECONDS = 20f;

        /// <summary>実プレイヤーが1人も居なくなった時刻（Time.unscaledTime）。居るときは -1。</summary>
        float m_ServerAbandonedSince = -1f;

        /// <summary>
        /// [ホスト] 無人になった卓が前ラウンドの残骸を抱えたままになっていないか監視して直す。
        ///
        /// ⚠️ これが無いと、ラウンドが <see cref="ServerEndRound"/> に到達しない経路を
        ///    1つでも踏んだ瞬間、その卓は RoundInProgress と NpcTakenOver 席を抱えたまま
        ///    ゲーム再起動まで二度と使えなくなる。しかも
        ///    <see cref="HasAnySeatedPlayer"/> が引き継ぎ席を数えないため他卓は巻き添えに
        ///    ならず、「1卓だけ永久に使用中」という原因の分かりにくい形で残る。
        ///    経路を1つずつ塞ぐだけでは、塞ぎ漏れた経路が同じ症状を再生産する。
        /// </summary>
        [Server]
        void ServerTickAbandonedTableWatchdog()
        {
            if (HasAnySeatedPlayer)
            {
                m_ServerAbandonedSince = -1f;
                return;
            }

            // 掃除する物が何も無い卓は計測もしない
            if (!m_RoundInProgress && !m_GameStarted && m_SubGameType == 0 && !HasAnyTakenOverSeat)
            {
                m_ServerAbandonedSince = -1f;
                return;
            }

            if (m_ServerAbandonedSince < 0f)
            {
                m_ServerAbandonedSince = Time.unscaledTime;
                return;
            }

            if (Time.unscaledTime - m_ServerAbandonedSince < ABANDONED_TABLE_RESET_GRACE_SECONDS)
                return;

            m_ServerAbandonedSince = -1f;
            string message =
                $"[CasinoTableSession] 無人の卓に前ラウンドの残骸が残っていたため初期化しました" +
                $"（{TableLogId} / ラウンド進行中={m_RoundInProgress} / 引き継ぎ席={HasAnyTakenOverSeat}）";
            Debug.LogWarning(message);
            SpaceCasino.Feedback.FeedbackLogBuffer.AddBreadcrumb(message);

            // ServerEndRound が引き継ぎ席の掃除と確定・要求フラグの初期化まで行う
            if (m_RoundInProgress)
                ServerEndRound();
            else
                ServerClearTakenOverSeats();

            ServerResetLobbyIfEmpty();
        }

        /// <summary>サーバー側の切断通知（SpaceCasinoNetworkManager.OnServerDisconnectから全卓へ呼ばれる）</summary>
        [Server]
        public void ServerHandleClientDisconnect(ulong steamId)
        {
            ServerReleaseSeatBySteamId(steamId, becauseDisconnect: true);

            // 切断者の入力待ちを即座に打ち切る（タイムアウトを待たずNPC代行へ移る）
            ServerAbortPendingInputsForAbandonedSeats();
        }

        [ClientRpc]
        void RpcNotifySeatAbandoned(int seatIndex, string displayName, ulong steamId)
        {
            // 自分で抜けた本人にまで「◯◯が退席しました」と出さない
            if (LocalSeatIndex < 0 || (steamId != 0 && steamId == NetworkSteamId.Local))
                return;
            OnSeatAbandoned?.Invoke(seatIndex, displayName);
        }

        /// <summary>ラウンド終了後のNPC引き継ぎ席の掃除（ゲーム側がラウンド終了時に呼ぶ）</summary>
        [Server]
        public void ServerClearTakenOverSeats()
        {
            for (int i = 0; i < m_Seats.Count; i++)
            {
                if (m_Seats[i].Occupant == TableSeatOccupant.NpcTakenOver)
                    m_Seats[i] = default;
            }
        }

        [Server]
        public void ServerBeginRound()
        {
            m_RoundInProgress = true;
            m_NextSequence = 0;
        }

        [Server]
        public void ServerEndRound()
        {
            m_RoundInProgress = false;
            ServerClearTakenOverSeats();

            // 次のラウンドは全員のベット確定を取り直す
            ServerClearAllBetConfirmed();
            ServerClearOwnerActionRequest();
            ServerClearOwnerNextPhaseRequest();
        }

        // ================= サブゲーム選択（PlayCardのゲーム種別・NPC数など） =================
        // NetworkIdentityを持つ本セッション（常時アクティブなNetworkRoot上）で保持する。
        // 卓オブジェクト側のブリッジをNetworkBehaviour化するとサスペンド惑星配下でスポーンされないため、
        // 同期状態はここへ集約する。

        [SyncVar] int m_SubGameType;
        [SyncVar] int m_SubGameParam;

        /// <summary>選択中のサブゲーム種別（PlayCard: PlayCardType のint値）。未選択は0</summary>
        public int SubGameType => m_SubGameType;

        /// <summary>サブゲームの付随パラメータ（PlayCard: NPC数）</summary>
        public int SubGameParam => m_SubGameParam;

        /// <summary>席0の卓オーナーがサブゲーム選択を提出したときサーバー上でのみ発火する（引数=種別, パラメータ）</summary>
        public event Action<int, int> OnSubGameSubmittedServer;

        /// <summary>[ホスト] サブゲーム選択を設定する。</summary>
        [Server]
        public void ServerSetSubGame(int subGameType, int subGameParam)
        {
            m_SubGameType = subGameType;
            m_SubGameParam = subGameParam;
        }

        /// <summary>[全員] 席0の卓オーナーがサブゲーム選択をホストへ提出する。サーバーで検証して反映する。</summary>
        [Command(requiresAuthority = false)]
        public void CmdSubmitSubGame(int subGameType, int subGameParam, NetworkConnectionToClient sender = null)
        {
            ulong steamId = ResolveSteamId(sender);
            // 卓オーナー（最も若い着席中の実プレイヤー）のみ許可する
            if (steamId == 0 || !IsOwnerSteamId(steamId))
                return;

            // ⚠️ 進行を回せる者が居ない卓では受理しない。受理してラウンドを立てると
            //    誰も進められないまま卓が塞がる。
            // ⚠️ 黙って捨ててはいけない。提出者は決定の配信を無期限に待つ作りなので
            //    （PlayCardCtrl の ConsumeGameSelectAsync にタイムアウトは無い）、
            //    断ったことを必ず本人へ返すこと。
            if (!m_ServerFlowDriverAlive && !IsHostSeated)
            {
                if (sender != null)
                    TargetTableClaimNotice(sender, TableSeatClaimResult.HostNotSeated);
                return;
            }

            m_SubGameType = subGameType;
            m_SubGameParam = subGameParam;
            OnSubGameSubmittedServer?.Invoke(subGameType, subGameParam);
        }

        // ================= 決定ストリーム =================

        /// <summary>
        /// [ホスト専用] 決定を発行して全クライアント（ホスト自身含む）へ配信する。
        /// ホストのゲームフローも、この後 ConsumeDecisionAsync で自分の発行した決定を消費して進むこと。
        /// </summary>
        [Server]
        public void PublishDecision(int seatIndex, int decisionType, long[] payload)
        {
            var decision = new TableDecision
            {
                Sequence = m_NextSequence++,
                SeatIndex = seatIndex,
                DecisionType = decisionType,
                Payload = payload ?? Array.Empty<long>(),
            };
            RpcReceiveDecision(decision);
        }

        [ClientRpc]
        void RpcReceiveDecision(TableDecision decision)
        {
            if (DetachedAuthorityEnabled && LocalSeatIndex < 0 && !m_LocalDecisionConsumerActive) return;
            // ラウンドの先頭決定（Sequence=0）で全キューを掃除する。
            // 前ラウンドの未消費決定や、途中参加時に断片受信した決定の混入を防ぐ
            if (decision.Sequence == 0)
                m_DecisionQueues.Clear();

            var key = (decision.SeatIndex, decision.DecisionType);
            if (!m_DecisionQueues.TryGetValue(key, out Queue<long[]> queue))
            {
                queue = new Queue<long[]>();
                m_DecisionQueues[key] = queue;
            }
            queue.Enqueue(decision.Payload);
        }

        /// <summary>
        /// [全クライアント共通] 指定席・種別の決定が届くまで待って取り出す。
        /// ゲームフローはランダム値・入力値を直接使わず、必ずこれで受け取ること。
        /// </summary>
        public async UniTask<long[]> ConsumeDecisionAsync(int seatIndex, int decisionType, CancellationToken token)
        {
            var key = (seatIndex, decisionType);
            while (true)
            {
                if (m_DecisionQueues.TryGetValue(key, out Queue<long[]> queue) && queue.Count > 0)
                    return queue.Dequeue();
                await UniTask.Yield(PlayerLoopTiming.Update, token);
            }
        }

        /// <summary>
        /// [全クライアント共通] 決定が既に届いていれば取り出す。届いていなければ待たずに false。
        /// ⚠️ 「決定の到着」と「別の条件」を同じループで見たいときに使う。
        ///    <see cref="ConsumeDecisionAsync"/> は届くまで戻らないので、待ちながら他方も見る、が書けない。
        /// </summary>
        public bool TryConsumeDecision(int seatIndex, int decisionType, out long[] payload)
        {
            if (m_DecisionQueues.TryGetValue((seatIndex, decisionType), out Queue<long[]> queue) && queue.Count > 0)
            {
                payload = queue.Dequeue();
                return true;
            }

            payload = null;
            return false;
        }

        /// <summary>
        /// [ホスト専用] リモートプレイヤー席の入力を待つ。
        /// タイムアウト・切断時は null を返す（呼び出し側がNPC AIで代行値を作って PublishDecision すること）。
        /// </summary>
        [Server]
        public async UniTask<long[]> ServerAwaitRemoteInputAsync(int seatIndex, int decisionType, CancellationToken token)
        {
            if (seatIndex < 0 || seatIndex >= m_Seats.Count ||
                m_Seats[seatIndex].Occupant != TableSeatOccupant.LocalOrRemotePlayer)
                return null;

            var key = (seatIndex, decisionType);
            var tcs = new UniTaskCompletionSource<long[]>();
            m_PendingRemoteInputs[key] = tcs;
            UniTaskCompletionSource<bool> readiness = null;
            if (m_DetachedAuthorityEnabled)
            {
                readiness = new UniTaskCompletionSource<bool>();
                m_ServerInputReadiness[key] = readiness;
                int request = ++m_NextInputRequest;
                m_ServerInputRequests[key] = request;
                RpcRequestDetachedInput(seatIndex, decisionType, request);
            }

            try
            {
                if (readiness != null)
                {
                    using var presentationCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                    using var presentationTimer = presentationCts.CancelAfterSlim(
                        TimeSpan.FromSeconds(m_RemotePresentationTimeoutSeconds), DelayType.Realtime);
                    try
                    {
                        if (!await readiness.Task.AttachExternalCancellation(presentationCts.Token)) return null;
                    }
                    catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
                }
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(token);
                using var timeoutTimer = timeoutCts.CancelAfterSlim(
                    TimeSpan.FromSeconds(m_RemoteDecisionTimeoutSeconds), DelayType.Realtime);
                try
                {
                    return await tcs.Task.AttachExternalCancellation(timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    return null; // タイムアウト → NPC代行
                }
            }
            finally
            {
                // 同じキーで張り直された別の待ち受けを巻き添えにしないよう、
                // 自分が登録したものであることを確認してから外す
                if (m_PendingRemoteInputs.TryGetValue(key, out var current) && current == tcs)
                {
                    m_PendingRemoteInputs.Remove(key);
                    m_ServerInputRequests.Remove(key);
                    m_ServerInputReadiness.Remove(key);
                }
            }
        }

        /// <summary>[ゲスト側] 自分の席の入力をホストへ送る（ホストが検証してPublishする）</summary>
        [Command(requiresAuthority = false)]
        public void CmdSubmitInput(int seatIndex, int decisionType, long[] payload, NetworkConnectionToClient sender = null)
        {
            if (m_DetachedAuthorityEnabled) return;
            ServerSubmitInput(seatIndex, decisionType, payload, sender);
        }

        [Server]
        void ServerSubmitInput(int seatIndex, int decisionType, long[] payload, NetworkConnectionToClient sender)
        {
            // なりすまし防止: 送信者が本当にその席の占有者かを検証する
            ulong steamId = ResolveSteamId(sender);
            if (seatIndex < 0 || seatIndex >= m_Seats.Count) return;
            if (m_Seats[seatIndex].Occupant != TableSeatOccupant.LocalOrRemotePlayer ||
                m_Seats[seatIndex].SteamId != steamId)
                return;

            // 待ち受けが張られていない入力は捨てる（m_PendingRemoteInputs の宣言のコメント参照）
            if (m_PendingRemoteInputs.TryGetValue((seatIndex, decisionType), out var tcs))
                tcs.TrySetResult(payload);
        }

        // ================= 物理演出Transformストリーム =================

        /// <summary>[ホスト] ストリーム対象を登録して配信を開始する（ロール開始時等）</summary>
        /// <param name="sendInterval">
        /// このストリームの送信間隔（秒）。0 以下なら Inspector の既定値を使う。
        /// ボールのように速く細かく動く物は短くする。
        /// </param>
        [Server]
        public void ServerBeginTransformStream(int streamId, Transform[] targets, float sendInterval = 0f)
        {
            m_ServerStreamTargets[streamId] = new ServerStreamState
            {
                Targets = targets,
                SendInterval = sendInterval > 0f ? sendInterval : m_StreamSendInterval,
                Timer = 0f,
            };
        }

        /// <summary>[ホスト] 配信を終了する（最終ポーズを1回Reliableで送って確定させる）</summary>
        [Server]
        public void ServerEndTransformStream(int streamId)
        {
            if (m_ServerStreamTargets.TryGetValue(streamId, out ServerStreamState stream))
            {
                RpcApplyStreamFrameReliable(BuildFrame(streamId, stream.Targets));
                m_ServerStreamTargets.Remove(streamId);
            }
        }

        /// <summary>
        /// [ゲスト] ストリームを適用するローカルTransform群を登録する（卓の初期化時に一度呼ぶ）。
        /// null を渡すと登録を解除し、以後のフレームを適用しない
        /// （ゲスト自身がローカル演出で同じTransformを動かしている間の二重書き込み防止）。
        /// </summary>
        public void RegisterClientStreamTargets(int streamId, Transform[] targets)
        {
            if (targets == null)
            {
                m_ClientStreams.Remove(streamId);
                return;
            }

            m_ClientStreams[streamId] = new ClientStreamState
            {
                Targets = targets,
                FromPositions = new Vector3[targets.Length],
                FromRotations = new Quaternion[targets.Length],
                ToPositions = new Vector3[targets.Length],
                ToRotations = new Quaternion[targets.Length],
            };
        }

        void LateUpdate()
        {
            // ホストは実体が動いているので配信だけ行う（受信側の補間は不要）
            if (isServer)
            {
                ServerTickAbandonedTableWatchdog();
                ServerTickTransformStreams();
                return;
            }

            ClientTickTransformStreams();
        }

        [Server]
        void ServerTickTransformStreams()
        {
            if (m_ServerStreamTargets.Count == 0) return;

            foreach (KeyValuePair<int, ServerStreamState> pair in m_ServerStreamTargets)
            {
                ServerStreamState stream = pair.Value;
                stream.Timer += Time.deltaTime;
                if (stream.Timer < stream.SendInterval) continue;

                stream.Timer = 0f;
                RpcApplyStreamFrame(BuildFrame(pair.Key, stream.Targets));
            }
        }

        /// <summary>[ゲスト] 受信済みの姿勢へ、次の受信までの想定時間をかけて寄せる。</summary>
        void ClientTickTransformStreams()
        {
            if (m_ClientStreams.Count == 0) return;

            foreach (ClientStreamState state in m_ClientStreams.Values)
            {
                if (!state.HasTarget || state.Duration <= 0f) continue;

                state.Elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(state.Elapsed / state.Duration);

                for (int i = 0; i < state.ValidCount; i++)
                {
                    if (state.Targets[i] == null) continue;
                    state.Targets[i].SetPositionAndRotation(
                        Vector3.Lerp(state.FromPositions[i], state.ToPositions[i], t),
                        Quaternion.Slerp(state.FromRotations[i], state.ToRotations[i], t));
                }

                // 補間し切ったら以降は動かさない（次の受信まで静止させる）
                if (t >= 1f) state.Duration = 0f;
            }
        }

        static TableStreamFrame BuildFrame(int streamId, Transform[] targets)
        {
            var frame = new TableStreamFrame
            {
                StreamId = streamId,
                Positions = new Vector3[targets.Length],
                Rotations = new Quaternion[targets.Length],
            };
            for (int i = 0; i < targets.Length; i++)
            {
                if (targets[i] == null) continue;
                frame.Positions[i] = targets[i].position;
                frame.Rotations[i] = targets[i].rotation;
            }
            return frame;
        }

        [ClientRpc(channel = Channels.Unreliable)]
        void RpcApplyStreamFrame(TableStreamFrame frame)
        {
            ApplyFrame(frame, snap: false);
        }

        [ClientRpc]
        void RpcApplyStreamFrameReliable(TableStreamFrame frame)
        {
            // 配信終了時の確定ポーズ。ここは補間せず即座に合わせる
            // （補間中に次の受信が来ない＝途中で止まった見た目のまま残るため）
            ApplyFrame(frame, snap: true);
        }

        void ApplyFrame(TableStreamFrame frame, bool snap)
        {
            if (isServer) return; // ホストは実体が動いている
            if (!m_ClientStreams.TryGetValue(frame.StreamId, out ClientStreamState state)) return;

            int count = Mathf.Min(state.Targets.Length, frame.Positions.Length);
            count = Mathf.Min(count, frame.Rotations.Length);
            state.ValidCount = count;

            // ⚠️ timeScale に影響されない時計を使うこと。ポーズやスローで timeScale を
            //    触ると受信間隔の見積もりが 0 になり、補間が下限値に張り付く。
            float now = Time.unscaledTime;

            // 1フレーム目と確定ポーズは補間の起点が無い／不要なので即座に合わせる
            if (snap || !state.HasTarget)
            {
                for (int i = 0; i < count; i++)
                {
                    state.FromPositions[i] = frame.Positions[i];
                    state.FromRotations[i] = frame.Rotations[i];
                    state.ToPositions[i] = frame.Positions[i];
                    state.ToRotations[i] = frame.Rotations[i];

                    if (state.Targets[i] != null)
                        state.Targets[i].SetPositionAndRotation(frame.Positions[i], frame.Rotations[i]);
                }

                state.HasTarget = true;
                state.Elapsed = 0f;
                state.Duration = 0f;
                state.LastArrivalTime = now;
                return;
            }

            // ⚠️ 補間の起点は「前回の受信値」ではなく「いま画面に出ている姿勢」にすること。
            //    前の区間を補間し切る前に次が届いたときに飛ばないようにするため。
            for (int i = 0; i < count; i++)
            {
                Transform target = state.Targets[i];
                state.FromPositions[i] = target != null ? target.position : frame.Positions[i];
                state.FromRotations[i] = target != null ? target.rotation : frame.Rotations[i];
                state.ToPositions[i] = frame.Positions[i];
                state.ToRotations[i] = frame.Rotations[i];
            }

            // 次の受信までの時間は、直前の受信間隔で見積もる（送信間隔がストリームごとに違うため）
            state.Duration = Mathf.Clamp(
                now - state.LastArrivalTime,
                MIN_STREAM_INTERPOLATION_SECONDS,
                MAX_STREAM_INTERPOLATION_SECONDS);
            state.LastArrivalTime = now;
            state.Elapsed = 0f;
        }

        // ================= 内部ヘルパ =================

        [Server]
        ulong ResolveSteamId(NetworkConnectionToClient sender)
        {
            // ホスト自身のCommand・ローカルテストの合成ID・実Steam接続を一元解決する
            return NetworkSteamId.OfConnection(sender);
        }

        [Server]
        string ResolveDisplayName(ulong steamId)
        {
            if (!SteamBootstrap.Initialized) return "Player";
            var id = new Steamworks.CSteamID(steamId);
            Steamworks.SteamFriends.RequestUserInformation(id, true);
            return Steamworks.SteamFriends.GetFriendPersonaName(id);
        }
    }
}
