using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Mirror;
using SpaceCasino.NPC;
using SpaceCasino.PlanetEnvironment.HomePlanet;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// ゲストが出した建築要求（設置・移動・回収）に対するホストの答え。
    /// ⚠️ 「拒否」と「不明」を混ぜないこと。ホストが実行したかどうかで、要求元が取るべき
    ///    後始末が正反対になる。拒否なら手元へ戻す、不明なら戻さない（詳細は
    ///    UIcanvasCtrl.BuildMode の各要求メソッドの注意書き）。
    /// </summary>
    public enum GuestRequestResult
    {
        /// <summary>ホストが承認して実行した。</summary>
        Approved,

        /// <summary>ホストが明示的に拒否した。ホスト側では何も起きていない。</summary>
        Rejected,

        /// <summary>
        /// 答えが得られなかった（切断・このオブジェクトの破棄・上限秒数の超過）。
        /// ホストが実行済みかどうかは分からない。
        /// </summary>
        Unknown,
    }

    /// <summary>配置物1件分のネットワーク転送用データ。Mirrorが自動でシリアライズする。</summary>
    public struct PlacedObjectNetData
    {
        public string UniqueId;
        public int DataIndex;
        public Vector3 LocalPosition;
        public Quaternion LocalRotation;

        /// <summary>
        /// この配置物を置いたゲストの SteamID。0 はホストが置いた物。
        /// ⚠️ ランタイム限定の情報でセーブには残らない。ホストがゲームを終えると全てホスト所有に戻る。
        /// </summary>
        public ulong OwnerSteamId;
    }

    /// <summary>
    /// ホストの緑化状態のネットワーク転送用データ。
    /// ⚠️ 緑化ポイントや到達段階といった「入力値」ではなく、
    ///    ホストがいま画面に出している「結果」を送ること。
    ///    入力値を送ってゲスト側で再評価すると、ホストが建築モード中で段階アップを
    ///    保留している間、ゲストだけ先の段階が見えてしまう。
    /// </summary>
    public struct HomePlanetGrowthNetData : System.IEquatable<HomePlanetGrowthNetData>
    {
        /// <summary>ホストがいま表示している段階。-1 は未確定。</summary>
        public int StageIndex;
        public int GreenPoints;
        public float LakeFillRatio;
        public float VegetationMultiplier;
        public float Greenness;
        public bool IsDebugOverride;

        /// <summary>まだホストの緑化状態が確定していない初期値。</summary>
        public static HomePlanetGrowthNetData Unknown => new HomePlanetGrowthNetData { StageIndex = -1 };

        public bool Equals(HomePlanetGrowthNetData other)
        {
            return StageIndex == other.StageIndex &&
                   GreenPoints == other.GreenPoints &&
                   LakeFillRatio.Equals(other.LakeFillRatio) &&
                   VegetationMultiplier.Equals(other.VegetationMultiplier) &&
                   Greenness.Equals(other.Greenness) &&
                   IsDebugOverride == other.IsDebugOverride;
        }

        public override bool Equals(object obj) => obj is HomePlanetGrowthNetData other && Equals(other);

        public override int GetHashCode() => System.HashCode.Combine(
            StageIndex, GreenPoints, LakeFillRatio, VegetationMultiplier, Greenness, IsDebugOverride);
    }

    /// <summary>
    /// ホスト惑星の配置物をゲストへ同期する。
    /// HomeSceneのシーンオブジェクト（NetworkIdentity付き）として配置する。
    ///
    /// このコンポーネントは 2 つ置く。1 つはホーム惑星（屋外）、もう 1 つは家の屋内で、
    /// どちらを担当するかは <see cref="m_IsHouseInterior"/> で決まる。屋内側は地形シードと
    /// 緑化の同期を持たず、配置物と掴みだけを扱う。
    ///
    /// ⚠️ 屋内側を屋外側と同じ GameObject に付けないこと。Mirror は NetworkIdentity 単位で
    ///    スポーンするため、同居させると 2 つの SyncDictionary が同じ identity に乗り、
    ///    どちらの掴みなのか区別できなくなる。
    /// </summary>
    public partial class PlanetNetworkSync : NetworkBehaviour
    {
        [Header("担当する惑星")]
        [Tooltip("true なら家の屋内を担当する。false ならホーム惑星（屋外）。" +
                 "⚠️ シーンに屋外用と屋内用を1つずつ置き、片方だけ true にすること")]
        [SerializeField] bool m_IsHouseInterior;

        /// <summary>
        /// シーン上の全インスタンス。屋外用と屋内用を取り違えないための名簿。
        ///
        /// ⚠️ <c>FindFirstObjectByType</c> で探し直さないこと。Mirror は切断時に
        ///    シーンオブジェクトを Destroy せず非アクティブにするだけなので、既定の検索では
        ///    見つからなくなる。<c>Awake</c> で載せて <c>OnDestroy</c> で降ろせば、
        ///    非アクティブでも名簿には残る。
        /// </summary>
        static readonly List<PlanetNetworkSync> s_Instances = new List<PlanetNetworkSync>();

        /// <summary>この同期が家の屋内を担当しているか。</summary>
        public bool IsHouseInterior => m_IsHouseInterior;
        // Mirrorの1メッセージ上限に収まるよう分割する
        const int SNAPSHOT_CHUNK_SIZE = 64;
        const float HOST_SEED_WAIT_TIMEOUT_SECONDS = 10f;

        /// <summary>
        /// ゲストが「自分側の準備（セーブのロード・惑星の解決）」を待つ上限秒数。
        /// ホスト待ちと分けてあるのは、タイトル表示中＝ブート処理中にも参加できるため。
        /// 新規セーブのブートは地形生成と草生成で10秒を超えることがある。
        /// </summary>
        const float GUEST_SELF_READY_TIMEOUT_SECONDS = 45f;

        PlanetCtrl m_Planet;
        readonly List<PlacedObjectNetData> m_SnapshotBuffer = new List<PlacedObjectNetData>();
        int m_ReceivedChunkCount;

        /// <summary>
        /// 配置物の所有者（UniqueId → SteamID）。ホストが置いた物は載せない（＝既定の 0 扱い）。
        /// ホスト側は <see cref="CmdGuestPlaceObject"/> で、ゲスト側はスナップショットと
        /// <see cref="RpcAddPlacedObject"/> で埋める。
        /// ⚠️ セーブには書かない。ホストがゲームを終えるとゲストの所有権は失われる（仕様）。
        /// </summary>
        readonly Dictionary<string, ulong> m_PlacedOwners = new Dictionary<string, ulong>();

        /// <summary>
        /// いま掴まれている配置物（UniqueId → 掴んでいるプレイヤーの SteamID）。ホスト権威。
        /// ここに載っている間、全クライアントがその実体を物理・配置判定・経路探索から外す
        /// （<see cref="PlanetCtrl.BeginGrabPlacedObject"/>）。
        /// ⚠️ セーブには書かない。掴んだまま落ちたら次回はホストが起動した時点で全て解除される。
        /// </summary>
        readonly SyncDictionary<string, ulong> m_GrabbedObjects = new SyncDictionary<string, ulong>();
        readonly SyncDictionary<string, BacksideShopVisitFrame> m_ShopVisits = new();
        readonly Dictionary<string, BacksideShopVisitSite> m_ClientShopVisuals = new();
        PlanetCtrl m_ShopClientPlanet;

        /// <summary>
        /// ホストのホーム惑星の地形生成シード。ゲストはこれで同じ地形を再生成する。
        /// ⚠️ ゲストはこの値を自分のセーブへ書き戻してはならない（自分の惑星の地形が変わってしまう）。
        /// </summary>
        [SyncVar] private uint m_PlanetSeed;

        /// <summary>
        /// ホストがいま適用している緑化状態。まだ届いていなければ StageIndex が -1。
        /// ゲストはこれで湖の水位・地表の緑み・草の量をホストへ合わせる。
        /// </summary>
        [SyncVar(hook = nameof(OnHostGrowthSynced))]
        private HomePlanetGrowthNetData m_HostGrowth = HomePlanetGrowthNetData.Unknown;

        /// <summary>ホストの惑星シード。まだ届いていなければ 0。</summary>
        public uint HostPlanetSeed => m_PlanetSeed;

        /// <summary>
        /// ゲストがホストの地形を反映し終えたか。
        /// 着地演出と配置物スナップショットの適用がこれを待つ。
        /// </summary>
        public bool IsGuestTerrainReady { get; private set; }

        /// <summary>ホスト地形の反映に失敗して参加を打ち切ったか。</summary>
        public bool HasGuestTerrainFailed { get; private set; }

        /// <summary>
        /// ホーム惑星（屋外）を担当する PlanetNetworkSync を返す（ゲスト側の待機で使う）。
        /// ⚠️ 引数なしの呼び出しは必ず屋外側を返す。屋内側が要る呼び出しは
        ///    <see cref="FindInScene(bool)"/> で明示すること。
        /// </summary>
        public static PlanetNetworkSync FindInScene() => FindInScene(houseInterior: false);

        /// <summary>
        /// 担当を指定して PlanetNetworkSync を返す。見つからなければ null。
        /// ⚠️ 非アクティブも含むこと。Mirror は切断時にシーンオブジェクトを Destroy せず
        ///    非アクティブにするだけなので、既定の検索だと参加を打ち切った直後に見つからなくなり、
        ///    待っている側が失敗フラグを読めない（だから名簿で持っている）。
        /// </summary>
        public static PlanetNetworkSync FindInScene(bool houseInterior)
        {
            for (int i = 0; i < s_Instances.Count; i++)
            {
                PlanetNetworkSync sync = s_Instances[i];
                if (sync != null && sync.m_IsHouseInterior == houseInterior) return sync;
            }

            return null;
        }

        /// <summary>惑星に付いている地形適用コンポーネントを解決する。</summary>
        bool TryResolveTerrainApplier(out HomePlanetTerrainApplier applier)
        {
            applier = null;
            PlanetCtrl planet = ResolvePlanet();
            return planet != null && planet.TryGetComponent(out applier);
        }

        /// <summary>
        /// この同期が受け持つ惑星。屋内担当なら家の屋内の惑星、それ以外はホーム惑星。
        ///
        /// ⚠️ 屋内の惑星は静的惑星なので SaveManager には登録されない。
        ///    <c>GetPlanetCtrl()</c> で引くと屋外のホーム惑星が返り、屋内の家具が
        ///    数千 m 先の屋外へ湧く。必ず HouseInteriorCtrl 経由で引くこと。
        /// </summary>
        PlanetCtrl ResolvePlanet()
        {
            if (m_Planet != null) return m_Planet;

            if (m_IsHouseInterior)
            {
                HouseInteriorCtrl interior = HouseInteriorCtrl.Current;
                m_Planet = interior != null ? interior.InteriorPlanet : null;
            }
            else if (SaveManager.Instance != null)
            {
                m_Planet = SaveManager.Instance.GetPlanetCtrl();
            }

            return m_Planet;
        }

        // ---------------- 掴み中の配置物（全員の画面で物理・判定・経路探索から外す） ----------------

        void Awake()
        {
            // ⚠️ 購読は Awake で1回だけ行う。Mirror の SyncObject はサーバー側の変更でも
            //    コールバックを呼ぶため、OnStartServer と OnStartClient の両方で購読すると
            //    ホストで二重に走る（適用自体は冪等だが、無駄な経路探索更新が倍になる）。
            m_GrabbedObjects.OnChange += OnGrabbedObjectsChanged;

            // ⚠️ 同じ担当が2つあると、どちらが引かれるかがヒエラルキーの並び任せになる。
            //    黙って動いてしまう種類の設定ミスなので、名簿へ載せる前に必ず知らせる。
            if (FindInScene(m_IsHouseInterior) != null)
            {
                Debug.LogWarning(
                    $"[PlanetNetworkSync] {(m_IsHouseInterior ? "屋内" : "屋外")}担当が既にあります。" +
                    $"{name} は重複です（担当の割り当てを見直してください）。", this);
            }

            s_Instances.Add(this);
        }

        void OnDestroy()
        {
            m_GrabbedObjects.OnChange -= OnGrabbedObjectsChanged;
            BacksideShopVisitSite.VisitChanged -= ServerOnShopVisitChanged;
            StopShopVisitClient();
            s_Instances.Remove(this);

            // ⚠️ OnStopClient だけでは足りない。シーンのアンロードで先に破棄される経路があり、
            //    そのとき応答待ちを放置すると、要求元の後始末（インベントリ枠の確保解除など）が
            //    永久に走らない。
            AbandonAllPendingGuestRequests();
        }

        void OnGrabbedObjectsChanged(
            SyncIDictionary<string, ulong>.Operation op, string uniqueId, ulong oldValue)
        {
            switch (op)
            {
                case SyncIDictionary<string, ulong>.Operation.OP_ADD:
                    ApplyGrabState(uniqueId, true);
                    break;
                case SyncIDictionary<string, ulong>.Operation.OP_REMOVE:
                    ApplyGrabState(uniqueId, false);
                    break;
                case SyncIDictionary<string, ulong>.Operation.OP_CLEAR:
                    // ⚠️ OnClear は objects.Clear() の「前」に呼ばれる契約なので、ここで全解除してよい
                    ResolvePlanet()?.ClearAllGrabbedPlacedObjects();
                    break;
                // OP_SET は掴み主が変わっただけで掴み状態は変わらないため何もしない
            }
        }

        void ApplyGrabState(string uniqueId, bool grabbed)
        {
            ResolvePlanet()?.SetPlacedObjectGrabbed(uniqueId, grabbed);
        }

        /// <summary>
        /// 受信済みの掴み状態を惑星へ貼り直す。
        /// 配置物を作り直したあと（スナップショット適用後）に必ず呼ぶこと。
        /// 実体が入れ替わると PlanetCtrl 側の退避情報は捨てられるため、これが無いと
        /// 途中参加したゲストの画面だけ、他人が掴んでいる物の当たり判定が生き残る。
        /// </summary>
        void ReapplyGrabStates()
        {
            PlanetCtrl planet = ResolvePlanet();
            if (planet == null) return;

            foreach (KeyValuePair<string, ulong> pair in m_GrabbedObjects)
                planet.BeginGrabPlacedObject(pair.Key);
        }

        /// <summary>
        /// 配置物の掴み状態を切り替える。マルチプレイ中はホストへ要求して全員へ配り、
        /// ソロ（または未接続）ならその場で適用する。
        /// <paramref name="houseInterior"/> には、その配置物が家の屋内にあるかを渡す。
        /// </summary>
        public static void RequestPlacedObjectGrab(string uniqueId, bool grabbed, bool houseInterior)
        {
            if (string.IsNullOrEmpty(uniqueId)) return;

            PlanetNetworkSync sync = FindInScene(houseInterior);
            if (sync != null && sync.isServer)
            {
                // ⚠️ ホストは Command を経由しないこと。Mirror はホストのローカル接続でも
                //    Command をキューに積み、処理は次のフレームになる。掴みの解除直後に走る
                //    即時セーブ（移動確定時）が、まだ「掴む前の姿勢」を書き出してしまう。
                sync.ServerApplyGrabRequest(uniqueId, NetworkSteamId.Local, grabbed);
                return;
            }

            if (sync != null && sync.isClient)
            {
                if (grabbed) sync.CmdBeginGrab(uniqueId);
                else sync.CmdEndGrab(uniqueId);
                return;
            }

            // ソロプレイ、またはまだ接続が確立していない: その場で適用する。
            // ⚠️ 屋内は SaveManager に登録されないので GetPlanetCtrl では引けない。
            PlanetCtrl localPlanet = houseInterior
                ? HouseInteriorCtrl.Current?.InteriorPlanet
                : SaveManager.Instance?.GetPlanetCtrl();
            localPlanet?.SetPlacedObjectGrabbed(uniqueId, grabbed);
        }

        /// <summary>
        /// ゲスト側の屋内へホストの内容を書き込むことを、屋内側へ知らせる。
        ///
        /// ⚠️ 屋内へ書き込むすべての経路から呼ぶこと（スナップショット・Rpc の追加/撤去/移動）。
        ///    呼び漏らすと、その経路で入った他人の家具が自分のセーブへ書き出される。
        /// </summary>
        void MarkInteriorShowingRemoteContent()
        {
            if (!m_IsHouseInterior || isServer) return;
            HouseInteriorCtrl.Current?.MarkShowingRemoteContent();
        }

        /// <summary>
        /// その配置物が「いま中に誰かがいる家」か。
        /// 中に人がいるあいだ、家は掴めず・動かせず・回収できない。
        ///
        /// ⚠️ 退室そのものは壊れない（戻り先は入室時に控えた屋外の立ち位置で、家の実体は見ていない）。
        ///    止めたいのは「家の中にいたのに、出たら家が消えている／別の場所にある」という
        ///    辻褄の合わない状態と、留守のあいだに家を動かされる不快さのほう。
        /// </summary>
        public static bool IsOccupiedHouse(GameObject placedObject)
        {
            if (placedObject == null) return false;
            if (!placedObject.TryGetComponent<HouseEntrance>(out _)) return false;

            // ⚠️ ロックするのは「その家に入っている人がいる」場合だけ。屋内は1部屋しかないので、
            //    在室しているだけで判定すると惑星上の全部の家が巻き添えで動かせなくなる。
            // ⚠️ PlacedObjectMarker が付いていない実体（惑星へ未登録）は、誰が中にいるか照合できない。
            //    その場合 null を渡し、IsHouseOccupied 側で「誰か1人でも屋内にいればロック」へ倒す。
            //    UniqueId のゲッター自体は空なら GUID を自己生成するので、空文字が返ることはない。
            string uniqueId = placedObject.TryGetComponent(out PlacedObjectMarker marker)
                ? marker.UniqueId
                : null;

            return HouseInteriorCtrl.IsHouseOccupied(uniqueId);
        }

        /// <summary>その配置物を、いま自分以外の誰かが掴んでいるか（ホスト側の検証用）。</summary>
        [Server]
        bool IsGrabbedByOther(string uniqueId, ulong steamId)
        {
            return m_GrabbedObjects.TryGetValue(uniqueId, out ulong holder) && holder != steamId;
        }

        /// <summary>
        /// その配置物を、いま自分以外の誰かが掴んでいるか（各クライアントの手元の同期状態で判定）。
        /// ソロプレイ（未接続）では常に false。
        /// ⚠️ 「掴まれているか」ではなく「他人が掴んでいるか」で見ること。自分が離した直後は
        ///    解除がホストを往復するまで手元の辞書に自分の掴みが残っており、
        ///    掴まれているかだけで弾くと自分の建築物を掴み直せない時間ができる。
        /// </summary>
        public static bool IsPlacedObjectGrabbedByOtherPlayer(string uniqueId, bool houseInterior)
        {
            if (string.IsNullOrEmpty(uniqueId)) return false;

            PlanetNetworkSync sync = FindInScene(houseInterior);
            if (sync == null || (!sync.isClient && !sync.isServer)) return false;

            return sync.m_GrabbedObjects.TryGetValue(uniqueId, out ulong holder) &&
                   holder != NetworkSteamId.Local;
        }

        /// <summary>
        /// [ホスト] 掴み要求を処理する本体。Command 経由でもホスト直呼びでもここへ集める。
        /// </summary>
        [Server]
        void ServerApplyGrabRequest(string uniqueId, ulong steamId, bool grabbed)
        {
            // ⚠️ uniqueId は信用できない入力。Mirror は長さ0の文字列を null として復元するため、
            //    そのまま Dictionary へ渡すと ArgumentNullException でこの接続が切られる。
            if (string.IsNullOrEmpty(uniqueId) || steamId == 0UL) return;

            if (grabbed)
            {
                PlanetCtrl planet = ResolvePlanet();
                if (planet == null) return;

                GameObject target = planet.FindPlacedObject(uniqueId);
                if (target == null) return;
                var activityArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planet);
                if (activityArea != null && !activityArea.CanPlace(target)) return;

                // ⚠️ 中に人がいる家は掴ませない。掴んだ時点で当たり判定と経路探索から
                //    外れ、そのまま動かせてしまう（IsOccupiedHouse の注意書きを読むこと）。
                if (IsOccupiedHouse(target))
                {
                    Debug.LogWarning(
                        $"[PlanetNetworkSync] 家の中に人がいるため掴み要求を拒否しました（UniqueId={uniqueId}）。");
                    return;
                }

                // ⚠️ 既に誰かが掴んでいるなら掴み主を上書きしない。上書きすると、
                //    先に掴んでいた側が離した時点で後発の掴みごと解除されてしまう。
                if (m_GrabbedObjects.ContainsKey(uniqueId)) return;

                m_GrabbedObjects[uniqueId] = steamId;
                ApplyGrabState(uniqueId, true);
                return;
            }

            // 自分が掴んでいる物だけ解除できる（他人の掴みを横から外させない）
            if (!m_GrabbedObjects.TryGetValue(uniqueId, out ulong holder) || holder != steamId) return;

            m_GrabbedObjects.Remove(uniqueId);
            ApplyGrabState(uniqueId, false);
        }

        [Command(requiresAuthority = false)]
        void CmdBeginGrab(string uniqueId, NetworkConnectionToClient sender = null)
        {
            ServerApplyGrabRequest(uniqueId, NetworkSteamId.OfConnection(sender), true);
        }

        [Command(requiresAuthority = false)]
        void CmdEndGrab(string uniqueId, NetworkConnectionToClient sender = null)
        {
            ServerApplyGrabRequest(uniqueId, NetworkSteamId.OfConnection(sender), false);
        }

        /// <summary>
        /// 切断したプレイヤーが掴んだままだった物を、屋外・屋内の両方から解放する
        /// （SpaceCasinoNetworkManager.OnServerDisconnect から呼ばれる）。
        /// ⚠️ 片方だけにしないこと。屋内で掴んだまま落ちた家具が、当たり判定を切られたまま残る。
        /// </summary>
        public static void ServerReleaseGrabsBySteamIdOnAll(ulong steamId)
        {
            for (int i = 0; i < s_Instances.Count; i++)
            {
                PlanetNetworkSync sync = s_Instances[i];
                if (sync != null && sync.isServer) sync.ServerReleaseGrabsBySteamId(steamId);
            }
        }

        /// <summary>
        /// 切断したプレイヤーが掴んだままだった物を、この担当分だけ解放する。
        /// ⚠️ これが無いと、掴んだまま落ちた建築物が誰にも当たらないまま永久に残る。
        /// ⚠️ 呼び出し側は原則 <see cref="ServerReleaseGrabsBySteamIdOnAll"/> を使うこと。
        /// </summary>
        [Server]
        public void ServerReleaseGrabsBySteamId(ulong steamId)
        {
            if (steamId == 0UL || m_GrabbedObjects.Count == 0) return;

            var releaseIds = new List<string>();
            foreach (KeyValuePair<string, ulong> pair in m_GrabbedObjects)
            {
                if (pair.Value == steamId) releaseIds.Add(pair.Key);
            }

            for (int i = 0; i < releaseIds.Count; i++)
            {
                m_GrabbedObjects.Remove(releaseIds[i]);
                ApplyGrabState(releaseIds[i], false);
            }
        }

        // ---------------- 配置物の所有者（ランタイム限定） ----------------

        /// <summary>
        /// 配置物の所有者を控える。0（＝ホスト所有）は既定値なので辞書からは落とす。
        /// </summary>
        void RememberPlacedOwner(string uniqueId, ulong ownerSteamId)
        {
            if (string.IsNullOrEmpty(uniqueId)) return;

            if (ownerSteamId == 0UL)
            {
                m_PlacedOwners.Remove(uniqueId);
                return;
            }

            m_PlacedOwners[uniqueId] = ownerSteamId;
        }

        /// <summary>
        /// その配置物をローカルプレイヤー自身が置いたか。
        /// ゲストのコンテキストメニューで「回収」を押せるかどうかの判定に使う。
        /// </summary>
        public bool IsPlacedObjectOwnedByLocalPlayer(string uniqueId)
        {
            if (string.IsNullOrEmpty(uniqueId)) return false;
            if (!m_PlacedOwners.TryGetValue(uniqueId, out ulong owner) || owner == 0UL) return false;

            ulong localSteamId = NetworkSteamId.Local;
            return localSteamId != 0UL && owner == localSteamId;
        }

        // ---------------- サーバー（ホスト）側 ----------------

        public override void OnStartServer()
        {
            // 屋内は手続き生成の地形も緑化も持たないため、シードと成長の同期には乗せない
            if (!m_IsHouseInterior)
            {
                SetHostPlanetSeedAsync(this.GetCancellationTokenOnDestroy()).Forget();
                ServerRefreshGrowth();
            }

            PlanetCtrl planet = ResolvePlanet();
            if (planet == null)
            {
                Debug.LogWarning(
                    $"[PlanetNetworkSync] {(m_IsHouseInterior ? "屋内" : "ホーム惑星")}の PlanetCtrl が見つかりません");
                return;
            }

            planet.OnPlacedObjectAdded += ServerOnPlacedObjectAdded;
            planet.OnPlacedObjectRemoved += ServerOnPlacedObjectRemoved;
            planet.OnPlacedObjectMoved += ServerOnPlacedObjectMoved;
            if (!m_IsHouseInterior)
            {
                BacksideShopVisitSite.VisitChanged += ServerOnShopVisitChanged;
                foreach (BacksideShopVisitSite site in BacksideShopVisitSite.ActiveSites)
                {
                    if (site.TryGetLocalVisit(planet, out string id, out BacksideShopVisitFrame frame))
                        m_ShopVisits[id] = frame;
                }
            }
            if (!m_IsHouseInterior && TryResolveTerrainApplier(out var terrain)) terrain.OnTerrainEdited += ServerOnTerrainEdited;
        }

        public override void OnStopServer()
        {
            BacksideShopVisitSite.VisitChanged -= ServerOnShopVisitChanged;
            m_ShopVisits.Clear();
            m_CasinoSoloOwners.Clear();
            m_CasinoSoloClaims.Clear();
            if (!m_IsHouseInterior && TryResolveTerrainApplier(out var terrain)) terrain.OnTerrainEdited -= ServerOnTerrainEdited;
            m_PlacedOwners.Clear();

            // 掴んだまま終了された物のコライダー・経路探索を戻す（OP_CLEAR が全員へ配られる）
            m_GrabbedObjects.Clear();

            if (m_Planet == null) return;
            m_Planet.OnPlacedObjectAdded -= ServerOnPlacedObjectAdded;
            m_Planet.OnPlacedObjectRemoved -= ServerOnPlacedObjectRemoved;
            m_Planet.OnPlacedObjectMoved -= ServerOnPlacedObjectMoved;
        }

        private void ServerOnShopVisitChanged(PlanetCtrl planet, string id, BacksideShopVisitFrame? frame)
        {
            if (planet != m_Planet) return;
            if (frame.HasValue) m_ShopVisits[id] = frame.Value;
            else m_ShopVisits.Remove(id);
        }

        /// <summary>参加したゲストへ現在の配置物全件を送る（SpaceCasinoNetworkManager.OnServerReadyから呼ばれる）。</summary>
        [Server]
        public void ServerSendSnapshot(NetworkConnectionToClient conn)
        {
            if (!m_IsHouseInterior) { ServerSendTerrainWorldSnapshotAsync(conn).Forget(); return; }

            PlanetCtrl planet = ResolvePlanet();
            if (planet == null) return;

            List<PlacedObjectSaveData> dataList = planet.GetPlacedObjectsData();
            int totalChunks = Mathf.Max(1, Mathf.CeilToInt((float)dataList.Count / SNAPSHOT_CHUNK_SIZE));

            for (int chunk = 0; chunk < totalChunks; chunk++)
            {
                int start = chunk * SNAPSHOT_CHUNK_SIZE;
                int count = Mathf.Min(SNAPSHOT_CHUNK_SIZE, dataList.Count - start);
                var items = new PlacedObjectNetData[Mathf.Max(0, count)];

                for (int i = 0; i < count; i++)
                {
                    PlacedObjectSaveData src = dataList[start + i];
                    m_PlacedOwners.TryGetValue(src.UniqueId, out ulong owner);
                    items[i] = new PlacedObjectNetData
                    {
                        UniqueId = src.UniqueId,
                        DataIndex = src.DataIndex,
                        LocalPosition = src.GetPosition(),
                        LocalRotation = src.GetRotation(),
                        OwnerSteamId = owner,
                    };
                }

                TargetReceiveSnapshotChunk(conn, chunk, totalChunks, items);
            }
        }

        private async UniTask SetHostPlanetSeedAsync(CancellationToken cancellationToken)
        {
            float elapsedSeconds = 0f;
            while (elapsedSeconds < HOST_SEED_WAIT_TIMEOUT_SECONDS)
            {
                SaveManager saveManager = SaveManager.Instance;
                if (saveManager != null && saveManager.IsPlanetSeedReady)
                {
                    m_PlanetSeed = saveManager.PlanetSeed;
                    return;
                }

                await UniTask.Yield(cancellationToken);
                elapsedSeconds += Time.unscaledDeltaTime;
            }

            Debug.LogWarning(
                "[PlanetNetworkSync] ホストの惑星シードが10秒以内に確定しなかったため、同期を諦めます。");
        }

        /// <summary>
        /// ホストがいま適用している緑化状態をゲストへ配る値として取り込む。
        /// 地形適用側の成長反映からも呼ばれるため、まだ成長が確定していない間は何もしない。
        /// </summary>
        public void ServerRefreshGrowth()
        {
            if (!isServer) return;

            // 屋内には地形も植生も無い。呼ばれても黙って何もしない（警告も出さない）
            if (m_IsHouseInterior) return;

            if (!TryResolveTerrainApplier(out HomePlanetTerrainApplier applier))
            {
                WarnGrowthSyncUnavailable("惑星の地形適用コンポーネントが見つかりません");
                return;
            }

            if (!applier.TryGetAppliedGrowthState(out HomePlanetGrowthState state))
            {
                // 起動直後は成長の初回適用がまだ終わっていないだけなので通常は無害。
                // ただし適用が失敗したまま復帰しないと緑化同期が無言で効かなくなるため、1回だけ警告する。
                WarnGrowthSyncUnavailable("ホストの成長状態がまだ確定していません");
                return;
            }

            m_HostGrowth = new HomePlanetGrowthNetData
            {
                StageIndex = state.StageIndex,
                GreenPoints = state.GreenPoints,
                LakeFillRatio = state.LakeFillRatio,
                VegetationMultiplier = state.VegetationMultiplier,
                Greenness = state.Greenness,
                IsDebugOverride = state.IsDebugOverride,
            };
        }

        bool m_HasWarnedGrowthSyncUnavailable;

        /// <summary>
        /// 緑化状態を配れない状態が続いていることを1回だけ警告する。
        /// ⚠️ 黙って諦めると「ゲストだけ惑星が枯れている」だけの症状になり原因を追えない。
        /// </summary>
        void WarnGrowthSyncUnavailable(string detail)
        {
            if (m_HasWarnedGrowthSyncUnavailable) return;
            m_HasWarnedGrowthSyncUnavailable = true;

            Debug.LogWarning(
                $"[PlanetNetworkSync] ホストの緑化状態をゲストへ配れません（{detail}）。" +
                "この状態が続くと、ゲストの惑星は段階0の見た目のままになります。");
        }

        [Server]
        void ServerOnPlacedObjectAdded(PlacedObjectMarker marker)
        {
            RpcAddPlacedObject(ToNetData(marker));
        }

        [Server]
        void ServerOnPlacedObjectRemoved(string uniqueId)
        {
            m_PlacedOwners.Remove(uniqueId);

            // 掴まれたまま撤去された物の掴み権も落とす（本人の CmdEndGrab を待たない）
            if (m_GrabbedObjects.Remove(uniqueId))
                ApplyGrabState(uniqueId, false);

            RpcRemovePlacedObject(uniqueId);
        }

        [Server]
        void ServerOnPlacedObjectMoved(PlacedObjectMarker marker)
        {
            RpcMovePlacedObject(ToNetData(marker));
        }

        /// <summary>
        /// 設置・移動の煙を、その操作を受け取ったこの画面で再生する。
        /// ⚠️ 煙を出す責任はこのクラスに集めてある。UIcanvasCtrl 側で出すのは
        ///    「自分がその場で確定させた」設置とホストの移動確定だけで、
        ///    それ以外（他プレイヤーの操作・ゲスト要求のホスト側適用・要求元ゲストへの反映）は
        ///    全部ここを通る。両方で出すと同じ操作で二重に発火する。
        /// </summary>
        static void PlayBuildEffect(GameObject obj)
        {
            if (obj == null) return;
            if (obj.TryGetComponent<BuildObjectCtrl>(out BuildObjectCtrl ctrl))
                ctrl.ActiveBuildEffect().Forget();
        }

        PlacedObjectNetData ToNetData(PlacedObjectMarker marker)
        {
            m_PlacedOwners.TryGetValue(marker.UniqueId, out ulong owner);
            return new PlacedObjectNetData
            {
                UniqueId = marker.UniqueId,
                DataIndex = marker.DataIndex,
                LocalPosition = marker.transform.localPosition,
                LocalRotation = marker.transform.localRotation,
                OwnerSteamId = owner,
            };
        }

        // ---------------- クライアント（ゲスト）側 ----------------

        public override void OnStartClient()
        {
            base.OnStartClient();

            // ホスト権威の惑星スナップショットを「ゲスト側からpull要求」する。
            // OnServerReady内でサーバーがpushするTargetRpcは、シーンオブジェクトのspawn直後という
            // タイミングでは受信側に届かないことがある（Mirrorの既知の挙動）。このオブジェクトの
            // spawn完了が保証されるOnStartClientのこの時点で明示的に要求し、確実に受信する。
            if (!isServer)
            {
                ResetTerrainWorldSession();
                // ⚠️ スナップショットの要求はここでは出さない。
                //    地形の作り直し（数秒）が終わってから要求することで、待っている間に
                //    ホストが建てた／壊した物も含んだ最新のスナップショットが届く。
                //    先に要求すると、待機中に届いた Rpc の結果を古いスナップショットが
                //    上書きして消してしまう。
                PrepareGuestTerrainAsync(m_TerrainSessionCts.Token).Forget();
            }
        }

        public override void OnStopClient()
        {
            base.OnStopClient();
            StopShopVisitClient();
            StopCasinoSoloClient();
            StopTerrainWorldSession();

            // 切断で所有者情報は失効する。次に別のホストへ参加したとき前回の所有権が
            // 残っていると、他人の物を自分の物と誤判定する。
            // ⚠️ ホストにとって m_PlacedOwners はサーバー権威データなので消さない。
            //    Mirror はサーバーを生かしたままクライアントだけ止められる（StopClient）ため、
            //    ここで無条件に消すと全ゲストの回収権が復旧不能で失われる。
            if (!isServer) m_PlacedOwners.Clear();

            // ⚠️ ゲストは掴み状態を自分で戻すこと。切断後もホストの辞書は届かないため、
            //    放置するとコライダーを切ったままの建築物がソロ復帰後も残る。
            //    ホストは OnStopServer 側の Clear() が全員分を解除する。
            if (!isServer) ResolvePlanet()?.ClearAllGrabbedPlacedObjects();

            m_SnapshotBuffer.Clear();
            m_ReceivedChunkCount = 0;

            // ⚠️ 切断したらホストからの応答はもう届かない。ここで畳まないと、応答待ちの
            //    設置・移動・回収が上限秒数いっぱい宙づりになり、その間に惑星から抜けると
            //    巻き戻しも枠の解放も行われないまま終わる。
            AbandonAllPendingGuestRequests();
        }

        private void StopShopVisitClient()
        {
            if (m_ShopClientPlanet != null)
                m_ShopClientPlanet.OnPlacementVisualChanged -= ApplyShopVisitSnapshot;
            m_ShopClientPlanet = null;
            m_ShopVisits.OnChange -= OnShopVisitChanged;
            ClearShopVisitVisuals();
        }

        private void StartShopVisitClient()
        {
            PlanetCtrl planet = ResolvePlanet();
            if (planet == null || m_ShopClientPlanet == planet) return;
            StopShopVisitClient();
            m_ShopClientPlanet = planet;
            planet.OnPlacementVisualChanged += ApplyShopVisitSnapshot;
            m_ShopVisits.OnChange += OnShopVisitChanged;
            ApplyShopVisitSnapshot();
        }

        private void ClearShopVisitVisuals()
        {
            foreach (BacksideShopVisitSite site in m_ClientShopVisuals.Values)
            {
                if (site != null) site.ApplyVisual(null);
            }
            m_ClientShopVisuals.Clear();
        }

        private void OnShopVisitChanged(SyncIDictionary<string, BacksideShopVisitFrame>.Operation operation,
            string id, BacksideShopVisitFrame oldFrame)
        {
            if (operation == SyncIDictionary<string, BacksideShopVisitFrame>.Operation.OP_CLEAR)
            {
                ClearShopVisitVisuals();
                return;
            }

            if (m_ClientShopVisuals.Remove(id, out BacksideShopVisitSite site) && site != null &&
                !m_ShopVisits.ContainsKey(id))
                site.ApplyVisual(null);
            if (m_ShopVisits.TryGetValue(id, out BacksideShopVisitFrame frame))
                ApplyShopVisitVisual(id, frame);
        }

        private void ApplyShopVisitSnapshot()
        {
            foreach (var entry in m_ShopVisits)
                ApplyShopVisitVisual(entry.Key, entry.Value);
        }

        private void ApplyShopVisitVisual(string id, BacksideShopVisitFrame frame)
        {
            if (m_ShopClientPlanet == null ||
                !m_ShopClientPlanet.TryGetRegisteredPlacement(id, out GameObject placed) ||
                !placed.TryGetComponent(out BacksideShopVisitSite site))
                return;

            site.ApplyVisual(frame, useNetworkClock: true);
            m_ClientShopVisuals[id] = site;
        }

        /// <summary>
        /// ゲスト: ホストのシードを待って、自分の惑星の地形をホストのものへ作り直す。
        /// ゲストはタイトル画面で参加するため、参加時点では自分のシードの地形が出来上がっている。
        /// 完了するまで着地演出と配置物スナップショットの適用を止める。
        ///
        /// ⚠️ どんな終わり方をしても IsGuestTerrainReady か HasGuestTerrainFailed の
        ///    どちらかを必ず立てること。両方 false のまま抜けると、待っている側
        ///    （着地演出・スナップショット適用）が復帰できない。
        /// </summary>
        async UniTaskVoid PrepareGuestTerrainAsync(CancellationToken cancellationToken)
        {
            try
            {
                await RunGuestTerrainPreparationAsync(cancellationToken);
            }
            catch (System.OperationCanceledException)
            {
                // GameObject の破棄によるキャンセルは正常終了として扱う。
            }
            catch (System.Exception exception)
            {
                Debug.LogError($"[PlanetNetworkSync] ゲストの地形反映で例外が発生しました: {exception}");
                AbortGuestJoin(MultiplayerDisconnectReason.TerrainRegenerateFailed);
            }
            finally
            {
                // 例外・キャンセルで抜けた場合の保険。待っている側を必ず解放する。
                if (!IsGuestTerrainReady && !HasGuestTerrainFailed)
                {
                    HasGuestTerrainFailed = true;
                }
            }
        }

        async UniTask RunGuestTerrainPreparationAsync(CancellationToken cancellationToken)
        {
            if (!MultiplayerSession.IsGuest)
            {
                // ホスト兼クライアント（ホスト自身のローカルクライアント）は作り直し不要。
                IsGuestTerrainReady = true;

                // ⚠️ 屋内はホスト自身へスナップショットを要求しないこと。屋内の実体は
                //    セーブの復元が作るもので、ホストがそれを持っている。まだ復元が
                //    終わっていないうちに空のスナップショットが往復すると、復元済みの
                //    家具を全消ししたうえでオートセーブが 0 件を書き出す。
                if (!m_IsHouseInterior) CmdRequestSnapshot();
                return;
            }

            // 屋内は手続き生成の地形を持たないので作り直しは要らない。屋内の惑星が
            // 解決できるようになるのだけ待って、ホストの家具を要求する。
            //
            // ⚠️ 参加の進捗（GuestJoinPhase）はここでは一切報告しないこと。あの進捗は
            //    屋外の地形生成を待たせるためのもので、屋内が先に「完了」を書き込むと
            //    地形がまだ出来ていないのに着地演出が始まる。
            if (m_IsHouseInterior)
            {
                if (!await WaitUntilAsync(
                        () => SaveManager.Instance != null &&
                              SaveManager.Instance.IsLoadCompleted &&
                              ResolvePlanet() != null,
                        GUEST_SELF_READY_TIMEOUT_SECONDS, cancellationToken))
                {
                    // ⚠️ ここで参加を打ち切らないこと。屋内が用意できないだけで
                    //    セッションごと落とすと、家に一歩も入らないプレイヤーまで巻き添えになる。
                    //    屋内は「家具が出ない空の部屋」に留め、屋外の参加は続行させる。
                    Debug.LogWarning(
                        "[PlanetNetworkSync] 屋内の惑星が時間内に解決できませんでした。" +
                        "家の中はホストの家具が出ない状態になります。");
                    HasGuestTerrainFailed = true;
                    return;
                }

                // ⚠️ 要求を出す前に印を立てること。応答より先に Rpc が届くことがある。
                MarkInteriorShowingRemoteContent();

                IsGuestTerrainReady = true;
                CmdRequestSnapshot();
                return;
            }

            // ① 自分側の準備（セーブのロード・惑星の解決）を待つ。
            //    タイトル表示中なら招待を受諾できるため、ブート処理の途中で参加することがある。
            //    新規セーブのブートは地形生成＋草生成で10秒を超えうるので、ホスト待ちとは別枠にする。
            MultiplayerSession.ReportGuestJoinProgress(GuestJoinPhase.Prepare, 0.5f);
            if (!await WaitUntilAsync(
                    () => SaveManager.Instance != null &&
                          SaveManager.Instance.IsLoadCompleted &&
                          TryResolveTerrainApplier(out _),
                    GUEST_SELF_READY_TIMEOUT_SECONDS, cancellationToken))
            {
                AbortGuestJoin(MultiplayerDisconnectReason.JoinPrepareTimeout);
                return;
            }

            StartShopVisitClient();

            // ② ホストのシードの到着を待つ。
            //    Steam 経由ならロビーのメタデータで接続前に受け取っているため、ここは即座に通る。
            MultiplayerSession.ReportGuestJoinProgress(GuestJoinPhase.ReceiveHostInfo, 0.5f);
            if (!await WaitUntilAsync(
                    () => m_PlanetSeed != 0u, HOST_SEED_WAIT_TIMEOUT_SECONDS, cancellationToken))
            {
                AbortGuestJoin(MultiplayerDisconnectReason.HostPlanetInfoTimeout);
                return;
            }

            MultiplayerSession.ReportGuestJoinProgress(GuestJoinPhase.ReceiveHostInfo, 1f);

            if (!MultiplayerSession.IsGuest)
            {
                // 待っている間に切断された。自分の惑星を作り変えてはならない。
                HasGuestTerrainFailed = true;
                return;
            }

            if (!TryResolveTerrainApplier(out HomePlanetTerrainApplier applier))
            {
                AbortGuestJoin(MultiplayerDisconnectReason.JoinPrepareTimeout);
                return;
            }

            if (!await applier.RegenerateWithHostSeedAsync(m_PlanetSeed, cancellationToken))
            {
                AbortGuestJoin(MultiplayerDisconnectReason.TerrainRegenerateFailed);
                return;
            }

            // 地形がホストのものになってから緑化状態を入れる（先に入れても捨てる地形への無駄処理）。
            ApplyHostGrowthToPlanet();

            m_IsGuestBaseTerrainReady = true;
            Debug.Log("[PlanetNetworkSync] ゲスト: ホストの地形の反映が完了しました。");

            // 地形が揃ったので、ここで初めてホストの配置物を要求する。
            MultiplayerSession.ReportGuestJoinProgress(GuestJoinPhase.ReceiveObjects, 0f);
            CmdRequestSnapshot();
            if (!await WaitUntilAsync(() => IsGuestTerrainReady || HasGuestTerrainFailed,
                    60f, cancellationToken)) AbortGuestJoin(MultiplayerDisconnectReason.JoinPrepareTimeout);
        }

        /// <summary>
        /// 条件が成立するまで待つ。期限切れなら false を返す。
        /// ⚠️ 経過時間は realtimeSinceStartup で測ること。地形生成で1フレーム数秒止まると、
        ///    unscaledDeltaTime の積算では数フレームで期限を使い切ってしまう。
        /// </summary>
        static async UniTask<bool> WaitUntilAsync(
            System.Func<bool> predicate, float timeoutSeconds, CancellationToken cancellationToken)
        {
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (!predicate())
            {
                if (Time.realtimeSinceStartup >= deadline) return false;
                await UniTask.Yield(cancellationToken);
            }

            return true;
        }

        /// <summary>
        /// ホストの地形を再現できなかったので参加を打ち切る。
        /// 地形が食い違ったまま滞在すると、建築物が地中や空中に見えて遊べないため。
        /// </summary>
        void AbortGuestJoin(MultiplayerDisconnectReason reason)
        {
            if (HasGuestTerrainFailed) return;
            HasGuestTerrainFailed = true;

            if (!MultiplayerSession.IsGuest)
            {
                // 既にセッションが終わっている（切断ダイアログは表示済み）。
                // ここで理由を残すと、次のセッションの切断ダイアログに古い理由が出る。
                return;
            }

            Debug.LogError($"[PlanetNetworkSync] ゲスト参加を中止します: {reason}");
            MultiplayerSession.PendingDisconnectReason = reason;

            if (NetworkClient.active && NetworkManager.singleton != null)
            {
                NetworkManager.singleton.StopClient();
                return;
            }

            // 既に接続が切れていると OnClientDisconnect が来ない。
            // 黙ってゲストのまま放置するとセーブが一切効かなくなるので、自分で終了させる。
            // 参加時に消した自分の配置物も戻す（空のままセーブへ書き戻されるのを防ぐ）。
            MultiplayerSession.PendingDisconnectReason = null;
            SaveManager.Instance?.RestoreLocalPlacedObjectsFromSave();
            MultiplayerSession.NotifyDisconnected(reason);
        }

        /// <summary>SyncVar でホストの緑化状態が届いたときに呼ばれる。</summary>
        void OnHostGrowthSynced(HomePlanetGrowthNetData oldValue, HomePlanetGrowthNetData newValue)
        {
            if (isServer) return; // ホスト自身は実体を持っているため何もしない
            ApplyHostGrowthToPlanet();
        }

        /// <summary>受信済みのホストの緑化状態を惑星へ反映する。まだ届いていなければ何もしない。</summary>
        void ApplyHostGrowthToPlanet()
        {
            if (m_HostGrowth.StageIndex < 0) return;
            if (!TryResolveTerrainApplier(out HomePlanetTerrainApplier applier)) return;

            applier.ApplyHostGrowth(new HomePlanetGrowthState
            {
                StageIndex = m_HostGrowth.StageIndex,
                StageProgress = 0f,
                LakeFillRatio = m_HostGrowth.LakeFillRatio,
                VegetationMultiplier = m_HostGrowth.VegetationMultiplier,
                Greenness = m_HostGrowth.Greenness,
                GreenPoints = m_HostGrowth.GreenPoints,
                IsDebugOverride = m_HostGrowth.IsDebugOverride,
            });
        }

        /// <summary>ゲスト: 自分のspawn完了後にホストへ惑星スナップショットを要求する。</summary>
        [Command(requiresAuthority = false)]
        void CmdRequestSnapshot(NetworkConnectionToClient sender = null)
        {
            ServerSendSnapshot(sender);
        }

        [TargetRpc]
        void TargetReceiveSnapshotChunk(NetworkConnectionToClient target, int chunkIndex, int totalChunks, PlacedObjectNetData[] items)
        {
            if (chunkIndex == 0)
            {
                m_SnapshotBuffer.Clear();
                m_ReceivedChunkCount = 0;
            }

            m_SnapshotBuffer.AddRange(items);
            m_ReceivedChunkCount++;

            if (m_ReceivedChunkCount >= totalChunks)
                ApplySnapshotAsync().Forget();
        }

        async UniTaskVoid ApplySnapshotAsync()
        {
            // 自分のセーブロード完了（IsLoadCompleted）を待ってから上書きする。
            // PlanetCtrl.IsReady は Start() のスキャンでセーブ復元より先に立つため、
            // IsReady で待つと LoadAsync 内の RestorePlacedObjects が後から走り、
            // 適用済みのホストスナップショットを Destroy で消してしまう（既存配置物が見えない不具合）。
            //
            // ⚠️ 併せてホスト地形の反映完了も待つこと（要求自体も反映後に出しているが二重の保険）。
            //    作り直しは配置物が空である前提で走るため、先に乗せると
            //    RepairPlacedObjectPositions や BRG 登録が入れ替え前の地形基準で動く。
            await UniTask.WaitUntil(
                () => SaveManager.Instance != null &&
                      SaveManager.Instance.IsLoadCompleted &&
                      ResolvePlanet() != null &&
                      (!MultiplayerSession.IsGuest || IsGuestTerrainReady || HasGuestTerrainFailed),
                cancellationToken: this.GetCancellationTokenOnDestroy());

            // 参加を打ち切った場合は配置物も乗せない（そのまま切断ダイアログへ）。
            if (HasGuestTerrainFailed)
            {
                m_SnapshotBuffer.Clear();
                return;
            }

            // ⚠️ 屋内はホストへ貼り直さない。屋内の実体はセーブの復元が作るもので、
            //    ホスト自身が権威を持っている。上書きすると、復元が終わる前に届いた
            //    空のスナップショットが家具を全消しし、そのままセーブへ書き出される。
            if (m_IsHouseInterior && isServer)
            {
                m_SnapshotBuffer.Clear();
                return;
            }

            // RestorePlacedObjects は実体を全消しして作り直す。所有者辞書も同時に作り直さないと、
            // スナップショット待ちの間に Rpc で入ったエントリが実体なしで残る。
            m_PlacedOwners.Clear();

            var dataList = new List<PlacedObjectSaveData>(m_SnapshotBuffer.Count);
            foreach (PlacedObjectNetData item in m_SnapshotBuffer)
            {
                dataList.Add(new PlacedObjectSaveData(
                    item.UniqueId, item.DataIndex, item.LocalPosition, item.LocalRotation));
                RememberPlacedOwner(item.UniqueId, item.OwnerSteamId);
            }
            m_SnapshotBuffer.Clear();

            // 既存の復元処理を流用してホストの惑星を再現する（ゲストのセーブには書き戻さない）
            MarkInteriorShowingRemoteContent();
            ResolvePlanet().RestorePlacedObjects(dataList, null);
            Debug.Log(
                $"[PlanetNetworkSync] ホストの{(m_IsHouseInterior ? "家の屋内" : "惑星")}" +
                $"スナップショット適用: {dataList.Count}件");

            // 実体を作り直したので、いま掴まれている物の除外を貼り直す
            ReapplyGrabStates();

            // ここまで来ればゲストの参加は完了。ローディング表示を閉じてよい。
            // ⚠️ 屋内側は完了を書き込まないこと。屋内は屋外より先に終わるため、
            //    ここで完了にすると屋外の地形生成を待たずに着地演出が始まる。
            if (MultiplayerSession.IsGuest && !m_IsHouseInterior)
                MultiplayerSession.CompleteGuestJoinProgress();
        }

        [ClientRpc]
        void RpcAddPlacedObject(PlacedObjectNetData item)
        {
            if (isServer) return; // ホスト自身は実体を持っているため何もしない
            if (!m_IsHouseInterior) { EnqueueTerrainWorldAction(() => ApplyAddedWorldObject(item)); return; }
            ApplyAddedWorldObject(item);
        }

        void ApplyAddedWorldObject(PlacedObjectNetData item)
        {
            // 自分が置いた物もこの経路で戻ってくる。ここで所有者を控えることで
            // 「回収」を押せるかどうかを判定できるようになる。
            RememberPlacedOwner(item.UniqueId, item.OwnerSteamId);
            MarkInteriorShowingRemoteContent();
            PlanetCtrl planet = ResolvePlanet();
            if (planet == null) return;

            // ⚠️ 既にこちらが持っている物かどうかを、作る前に見ておくこと。
            //    ApplyRemotePlacedObject は既存なら何もせず返るので、後から見ても区別できず、
            //    スナップショットで作られた物に同じ Rpc が重なると煙だけ出てしまう。
            bool alreadyExists = planet.FindPlacedObject(item.UniqueId) != null;

            planet.ApplyRemotePlacedObject(item.UniqueId, item.DataIndex, item.LocalPosition, item.LocalRotation);

            // ⚠️ 参加時のスナップショット復元はこの経路を通らない（別の TargetRpc が
            //    まとめて作り直す）。ここで煙を出しても入室した瞬間に全部の建築物から
            //    煙が噴くことはない。
            if (!alreadyExists) PlayBuildEffect(planet.FindPlacedObject(item.UniqueId));
        }

        [ClientRpc]
        void RpcRemovePlacedObject(string uniqueId)
        {
            if (isServer) return;
            if (!m_IsHouseInterior) { EnqueueTerrainWorldAction(() => ApplyRemovedWorldObject(uniqueId)); return; }
            ApplyRemovedWorldObject(uniqueId);
        }

        void ApplyRemovedWorldObject(string uniqueId)
        {
            m_PlacedOwners.Remove(uniqueId);
            MarkInteriorShowingRemoteContent();
            ResolvePlanet()?.RemoveRemotePlacedObject(uniqueId);
        }

        [ClientRpc]
        void RpcMovePlacedObject(PlacedObjectNetData item)
        {
            if (isServer) return;
            if (!m_IsHouseInterior) { EnqueueTerrainWorldAction(() => ApplyMovedWorldObject(item)); return; }
            ApplyMovedWorldObject(item);
        }

        void ApplyMovedWorldObject(PlacedObjectNetData item)
        {
            MarkInteriorShowingRemoteContent();
            PlanetCtrl planet = ResolvePlanet();
            if (planet == null) return;

            planet.MoveRemotePlacedObject(item.UniqueId, item.LocalPosition, item.LocalRotation);

            // ⚠️ 要求元のゲストにもこの Rpc は届く。移動を要求した本人の煙もここで出るので、
            //    UIcanvasCtrl の RequestGuestMove 側では出さないこと。
            PlayBuildEffect(planet.FindPlacedObject(item.UniqueId));
        }

        // ---------------- ゲスト建築（ホスト権威） ----------------

        /// <summary>
        /// ゲスト要求の応答を諦めるまでの秒数。
        /// ⚠️ これは通常の待ち時間ではなく「ホストが応答を返し損ねた」ときだけの保険。
        ///    Command とその応答は信頼順序付きの経路を通るので、繋がっている限り答えは必ず届く。
        ///    ここを短くすると、遅れて届いただけの承認を「拒否」と誤断定して次の壊れ方をする:
        ///      ・設置 → ホストには建ったのに手持ちも減らず、Rpc で実体が現れて複製になる
        ///      ・移動 → 失敗SEを鳴らして旧位置へ巻き戻した直後に Rpc が新位置へ戻し、煙まで出る
        ///      ・回収 → 惑星から消えたのに手元にも入らず1個消える
        ///    ゲスト側の1フレームが数秒詰まる場面（地形生成・GC・シーン読み込み）は実在するので、
        ///    5秒では足りなかった。本当に答えが来なくなる場合（切断・破棄）は
        ///    AbandonAllPendingGuestRequests が即座に畳むため、この上限に頼る必要はない。
        /// </summary>
        const float GUEST_REQUEST_TIMEOUT_SECONDS = 30f;

        int m_NextRequestId = 1;
        readonly Dictionary<int, UniTaskCompletionSource<GuestRequestResult>> m_PendingRequests = new();

        /// <summary>
        /// ゲスト要求を1件発行し、ホストの答えを待つ。
        /// <paramref name="sendCommand"/> には払い出した requestId を渡すので、それを添えて Cmd を投げること。
        /// </summary>
        async UniTask<GuestRequestResult> SendGuestRequestAsync(System.Action<int> sendCommand)
        {
            int requestId = m_NextRequestId++;
            var tcs = new UniTaskCompletionSource<GuestRequestResult>();
            m_PendingRequests[requestId] = tcs;

            try
            {
                // ⚠️ 送信も try の中に入れること。外に出すと、送信が例外で抜けたときに
                //    m_PendingRequests のエントリが永久に残る。
                try
                {
                    sendCommand(requestId);
                }
                catch (System.Exception ex)
                {
                    // ⚠️ 送信そのものが失敗したなら、ホスト側では何も起きていない。ここは
                    //    Unknown ではなく Rejected を返すこと。Unknown にすると、設置は
                    //    送る前に減らした手持ちを戻さないため、送ってすらいない物のために1個消える。
                    Debug.LogWarning(
                        $"[PlanetNetworkSync] ゲスト要求の送信に失敗しました（requestId={requestId}）: {ex.Message}");
                    return GuestRequestResult.Rejected;
                }

                // ⚠️ 上限の計測は実時間で行うこと。UniTask の Timeout は既定が DelayType.DeltaTime で、
                //    timeScale を 0 にする画面（メニュー等）を開いている間は上限が進まず、
                //    「30秒で諦める」という約束が果たされないまま待ち続ける。
                return await tcs.Task.Timeout(
                    System.TimeSpan.FromSeconds(GUEST_REQUEST_TIMEOUT_SECONDS), DelayType.Realtime);
            }
            catch (System.TimeoutException)
            {
                // ここに来るのはホスト側が応答を返さなかったときだけ（切断は OnStopClient が畳む）。
                // 黙って畳むと「たまに同期されない」としか観測できないので必ず残す。
                Debug.LogWarning(
                    $"[PlanetNetworkSync] ホストからの応答が{GUEST_REQUEST_TIMEOUT_SECONDS}秒間ありませんでした" +
                    $"（requestId={requestId}）。結果不明として扱います。");
                return GuestRequestResult.Unknown;
            }
            finally
            {
                m_PendingRequests.Remove(requestId);
            }
        }

        /// <summary>
        /// 応答待ちのゲスト要求を全部「結果不明」で畳む。「もう答えは来ない」と確定したとき
        /// （切断・このオブジェクトの破棄）だけ呼ぶこと。
        /// ⚠️ 拒否として畳んではいけない。ホストが実行済みかもしれず、要求元が手元へ戻すと複製になる。
        /// ⚠️ 結果を入れる前に辞書を空にすること。UniTaskCompletionSource は TrySetResult の中で
        ///    待っている側の続きを同期実行するため、辞書を列挙しながら結果を入れると
        ///    SendGuestRequestAsync の finally の Remove が列挙中の辞書を触って例外になる。
        /// </summary>
        void AbandonAllPendingGuestRequests()
        {
            if (m_PendingRequests.Count == 0) return;

            var pending = new UniTaskCompletionSource<GuestRequestResult>[m_PendingRequests.Count];
            m_PendingRequests.Values.CopyTo(pending, 0);
            m_PendingRequests.Clear();

            foreach (UniTaskCompletionSource<GuestRequestResult> tcs in pending)
                tcs.TrySetResult(GuestRequestResult.Unknown);
        }

        /// <summary>
        /// 全インスタンスの応答待ちが片付くまで待つ（上限つき）。
        /// ⚠️ ゲストが自分から退出するとき、専用枠を保存する前に必ず通すこと。
        ///    先に切断してしまうと答えは二度と来ず、ホストが実行済みの要求まで「結果不明」で
        ///    畳むことになる（設置は手持ちが1個消え、回収は取り戻せない）。まだ繋がっている
        ///    うちに決着させれば、その取りこぼしがまるごと無くなる。
        /// ⚠️ 上限の計測は realtimeSinceStartup で行うこと。退出経路は timeScale を落とした
        ///    状態から呼ばれることがあり、Time.time では上限が来ない。
        /// </summary>
        public static async UniTask WaitForPendingGuestRequestsAsync(float timeoutSeconds)
        {
            float deadline = Time.realtimeSinceStartup + Mathf.Max(0f, timeoutSeconds);

            while (HasPendingGuestRequests())
            {
                if (Time.realtimeSinceStartup >= deadline)
                {
                    Debug.LogWarning(
                        "[PlanetNetworkSync] 応答待ちの建築要求が残ったまま退出します。" +
                        "ホストが実行済みだった分は取りこぼされます。");
                    return;
                }

                await UniTask.Yield(PlayerLoopTiming.Update);
            }
        }

        /// <summary>
        /// いまゲスト要求を送れる接続状態か。
        /// ⚠️ FindInScene はインスタンスの有無しか見ない（Mirror は切断時にシーンオブジェクトを
        ///    Destroy せず非アクティブにするだけなので、名簿からはそのまま返る）。そして
        ///    Mirror の Command は接続していないとエラーログを出すだけで例外を投げず黙って消える。
        ///    設置は要求を送る前に手持ちを減らすので、ここを見ないと「送れていないのに1個消えた」
        ///    という取り返しのつかない結果になる。
        /// </summary>
        public bool CanSendGuestRequest => isClient && NetworkClient.active && NetworkClient.isConnected;

        /// <summary>どこかのインスタンスに応答待ちが残っているか。</summary>
        static bool HasPendingGuestRequests()
        {
            for (int i = 0; i < s_Instances.Count; i++)
            {
                PlanetNetworkSync sync = s_Instances[i];
                if (sync != null && sync.m_PendingRequests.Count > 0) return true;
            }

            return false;
        }

        /// <summary>ゲスト（クライアント）: 配置要求を送り、ホストの答えを待つ。</summary>
        public UniTask<GuestRequestResult> RequestGuestPlaceAsync(
            int dataIndex, Vector3 localPosition, Quaternion localRotation)
        {
            return SendGuestRequestAsync(
                requestId => CmdGuestPlaceObject(dataIndex, localPosition, localRotation, requestId));
        }

        /// <summary>ゲスト（クライアント）: 既存配置物の移動要求を送り、ホストの答えを待つ。</summary>
        public UniTask<GuestRequestResult> RequestGuestMoveAsync(
            string uniqueId, Vector3 localPosition, Quaternion localRotation)
        {
            return SendGuestRequestAsync(
                requestId => CmdGuestMoveObject(uniqueId, localPosition, localRotation, requestId));
        }

        /// <summary>ゲスト（クライアント）: 自分が置いた配置物の回収要求を送り、ホストの答えを待つ。</summary>
        public UniTask<GuestRequestResult> RequestGuestCollectAsync(string uniqueId)
        {
            return SendGuestRequestAsync(requestId => CmdGuestCollectObject(uniqueId, requestId));
        }

        [Command(requiresAuthority = false)]
        void CmdGuestPlaceObject(int dataIndex, Vector3 localPosition, Quaternion localRotation,
            int requestId, NetworkConnectionToClient sender = null)
        {
            if (RejectGuestEditDuringTerrainChange(sender, requestId)) return;
            if (!IsSanePlanetLocalPose(localPosition, localRotation))
            {
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }
            // ⚠️ 屋内はゲストには見せるだけ。屋内に家具を置く・動かす・回収できるのは
            //    家の主（ホスト）だけという仕様なので、屋内担当へ来たゲスト要求は無条件で拒む。
            //    UI 側でも塞いでいるが、Command は改造クライアントから直接呼べるため、
            //    権限をコードで保証しているのはここだけになる。
            if (m_IsHouseInterior)
            {
                Debug.LogWarning(
                    "[PlanetNetworkSync] 屋内へのゲスト要求を拒否しました（屋内に置けるのは家の主だけです）。");
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }

            PlanetCtrl planet = ResolvePlanet();
            bool ok = false;

            if (planet != null)
            {
                BuildObjectData data = SaveManager.Instance != null
                    ? SaveManager.Instance.GetBuildDataByDataIndex(dataIndex)
                    : null;
                if (data != null && data.BuildObjPrefab != null)
                {
                    GameObject obj = Instantiate(data.BuildObjPrefab, planet.transform);
                    obj.transform.localPosition = localPosition;
                    obj.transform.localRotation = localRotation;

                    // ⚠️ 所有者は RegisterPlacedObject より必ず前に控えること。
                    var activityArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planet);
                    if (activityArea != null && !activityArea.CanPlace(obj))
                    {
                        Destroy(obj);
                        TargetGuestRequestResult(sender, requestId, false);
                        return;
                    }
                    //    Register は同期的に RpcAddPlacedObject まで走るため、後から入れると
                    //    「所有者なし（＝ホストの物）」として配信され、置いた本人が回収できなくなる。
                    if (!obj.TryGetComponent<PlacedObjectMarker>(out PlacedObjectMarker marker))
                        marker = obj.AddComponent<PlacedObjectMarker>();
                    RememberPlacedOwner(marker.UniqueId, NetworkSteamId.OfConnection(sender));

                    // 既存の設置確定経路。OnPlacedObjectAdded → RpcAddPlacedObject で全員へ配信される
                    planet.RegisterPlacedObject(obj, dataIndex);

                    // ⚠️ RegisterPlacedObject はダーティ化しない。ここで立てないと、
                    //    ゲストが置いた物はホストのセーブに残らず、次の起動で消える。
                    SaveManager.Instance?.MarkDirty();

                    // ⚠️ ホストはこの経路でしか実体を持たない（RpcAddPlacedObject は
                    //    isServer で弾かれる）。ここで出さないとホストの画面にだけ煙が出ない。
                    PlayBuildEffect(obj);
                    ok = true;
                }
            }

            TargetGuestRequestResult(sender, requestId, ok);
        }

        /// <summary>
        /// ゲストから届いた惑星ローカルの姿勢が正気かを確かめる。
        /// ⚠️ NaN・無限大・桁外れの座標をホスト側の Transform へ書いてはいけない。
        ///    Collider.bounds から外接半径を取る処理（経路探索の局所更新）が、
        ///    遠方座標では float の丸めだけで半径数万まで膨らみ、走査が終わらなくなる。
        /// </summary>
        static bool IsSanePlanetLocalPose(Vector3 localPosition, Quaternion localRotation)
        {
            // 惑星ローカル座標の許容範囲。惑星の半径より十分大きく、桁外れは通さない値
            const float MaxLocalDistance = 1000f;

            if (float.IsNaN(localPosition.x) || float.IsInfinity(localPosition.x) ||
                float.IsNaN(localPosition.y) || float.IsInfinity(localPosition.y) ||
                float.IsNaN(localPosition.z) || float.IsInfinity(localPosition.z))
            {
                return false;
            }
            if (localPosition.sqrMagnitude > MaxLocalDistance * MaxLocalDistance) return false;

            float rotationSqrMagnitude = localRotation.x * localRotation.x + localRotation.y * localRotation.y
                                       + localRotation.z * localRotation.z + localRotation.w * localRotation.w;
            if (float.IsNaN(rotationSqrMagnitude) || float.IsInfinity(rotationSqrMagnitude)) return false;
            // 正規化されていないクォータニオンはスケールとして効き、bounds を膨らませる
            return Mathf.Abs(rotationSqrMagnitude - 1f) <= 0.01f;
        }

        /// <summary>
        /// ゲストの移動要求。ホスト側の実体を動かし、RpcMovePlacedObject で全員へ配る。
        /// 所有者は問わない（ゲストはホストが置いた物も模様替えできる仕様）。
        /// 同時操作のロックは持たないので、最後に届いた要求の位置になる。
        /// </summary>
        [Command(requiresAuthority = false)]
        void CmdGuestMoveObject(string uniqueId, Vector3 localPosition, Quaternion localRotation,
            int requestId, NetworkConnectionToClient sender = null)
        {
            if (RejectGuestEditDuringTerrainChange(sender, requestId)) return;
            // ⚠️ 屋内はゲストには見せるだけ。屋内に家具を置く・動かす・回収できるのは
            //    家の主（ホスト）だけという仕様なので、屋内担当へ来たゲスト要求は無条件で拒む。
            //    UI 側でも塞いでいるが、Command は改造クライアントから直接呼べるため、
            //    権限をコードで保証しているのはここだけになる。
            if (m_IsHouseInterior)
            {
                Debug.LogWarning(
                    "[PlanetNetworkSync] 屋内へのゲスト要求を拒否しました（屋内に置けるのは家の主だけです）。");
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }

            PlanetCtrl planet = ResolvePlanet();

            // ⚠️ uniqueId は信用できない入力。Mirror は長さ0の文字列を null として復元するため、
            //    そのまま Dictionary へ渡すと ArgumentNullException でこの接続が切られる。
            // ⚠️ 座標も同じく信用できない入力。NaN や桁外れの値をそのまま Transform へ書くと、
            //    Collider.bounds が float の丸めだけで巨大化し、経路探索の局所更新が
            //    走査範囲の爆発でホストごと固まる。Transform を触る前にここで弾く。
            GameObject obj = planet != null && !string.IsNullOrEmpty(uniqueId)
                             && IsSanePlanetLocalPose(localPosition, localRotation)
                ? planet.FindPlacedObject(uniqueId)
                : null;
            bool ok = false;

            // ⚠️ ホスト自身が掴んでいる最中の物は動かさせない。割り込ませると、
            //    ホストが掴んだ時点で控えている「移動前の影響範囲」と実際の位置が食い違い、
            //    ホストが確定またはキャンセルしたあとも旧位置のノードが通行不可のまま取り残される。
            //    要求元のゲストは既存の失敗経路で旧位置へ戻るので、全員の画面は一致する。
            // ⚠️ Unity の偽 null を見るため、`?.` ではなく明示的に比較すること
            //    （破棄済みのコンポーネントを掴んだままガードを素通りさせない）。
            UIcanvasCtrl hostUi = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
            if (obj != null && hostUi != null && hostUi.IsMovingPlacedObject(obj))
            {
                Debug.LogWarning(
                    $"[PlanetNetworkSync] ホストが移動中のためゲストの移動要求を拒否しました（UniqueId={uniqueId}）。" +
                    "要求元の画面では元の位置へ戻ります。");
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }

            // ⚠️ 中に人がいる家は動かさせない（IsOccupiedHouse の注意書きを読むこと）。
            if (obj != null && IsOccupiedHouse(obj))
            {
                Debug.LogWarning(
                    $"[PlanetNetworkSync] 家の中に人がいるためゲストの移動要求を拒否しました（UniqueId={uniqueId}）。" +
                    "要求元の画面では元の位置へ戻ります。");
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }

            // ⚠️ 他のゲストが掴んでいる最中の物も動かさせない。割り込ませると、
            //    掴んでいる側が控えている「掴む前の姿勢」と実体が食い違い、
            //    その人がキャンセルしたときに旧位置ではない場所へ戻ってしまう。
            if (obj != null && IsGrabbedByOther(uniqueId, NetworkSteamId.OfConnection(sender)))
            {
                Debug.LogWarning(
                    $"[PlanetNetworkSync] 他のプレイヤーが掴んでいるためゲストの移動要求を拒否しました（UniqueId={uniqueId}）。" +
                    "要求元の画面では元の位置へ戻ります。");
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }

            // obj が null なのは、要求が届くまでの間にホストか他のゲストが撤去した場合
            var moveArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planet);
            if (obj != null && moveArea != null && (!moveArea.CanPlace(obj) ||
                !moveArea.CanPlace(obj, planet.transform.TransformPoint(localPosition), planet.transform.rotation * localRotation)))
            {
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }
            if (obj != null)
            {
                // ⚠️ 他プレイヤーが動かした物をこちらで追随させるのは、ゲスト側の
                //    RpcMovePlacedObject と同じ状況なので実装も同じものを使う。
                //    Transform の書き込み・Physics.SyncTransforms・BRG 行列の焼き直し・
                //    経路探索の局所更新（旧位置＋新位置をフレーム分散）を内部で行う。
                // ⚠️ NotifyPlacedObjectsMoved は使わない。あちらは全ノード再評価で、
                //    ゲストが1回移動するたびホストが約650ms固まる。
                planet.MoveRemotePlacedObject(uniqueId, localPosition, localRotation);

                // ⚠️ 全員への配信（OnPlacedObjectMoved → RpcMovePlacedObject）は
                //    NPC の再配置より先に行うこと。判断基準は「途中で例外が出たとき、
                //    どちらの半端な状態がましか」。配信が後ろだと、ホストだけ新位置・
                //    他プレイヤーは旧位置という食い違いが誰にも気づかれずに残る。
                //    先に配信しておけば、少なくとも全員の画面は一致する。
                planet.NotifyPlacedObjectMoved(obj);

                // ⚠️ ホストはこの経路でしか動かない（RpcMovePlacedObject は isServer で弾かれる）。
                //    ここで出さないとホストの画面にだけ煙が出ない。
                //    配信より後ろに置くのは、上のコメントと同じ理由（先に全員の画面を揃える）。
                PlayBuildEffect(obj);

                NpcSpawnManager.Instance?.RespawnNpcsOverlappingBuildObject(obj);

                // ⚠️ 即時セーブは呼ばない。ゲストの入力でホストのディスク書き込みを
                //    起こせるようにすると、模様替えの連打がそのままI/Oの連打になる。
                //    （同時書き込みの競合そのものは SaveManager 側で直列化済みなので、
                //     そちらは理由にならない。）
                //    ここで立てたダーティは180秒オートセーブか終了時セーブが拾う。
                SaveManager.Instance?.MarkDirty();
                ok = true;
            }
            else
            {
                // ⚠️ 黙って拒否しない。要求元のゲストは失敗として見た目を旧位置へ巻き戻すため、
                //    ログが無いと「移動が同期されない」としか観測できず原因を追えない。
                Debug.LogWarning(
                    $"[PlanetNetworkSync] ゲストの移動要求を拒否しました（UniqueId={uniqueId}、" +
                    $"座標={localPosition}、" +
                    $"惑星={(planet != null ? "解決済み" : "未解決")}）。要求元の画面では元の位置へ戻ります。");
            }

            TargetGuestRequestResult(sender, requestId, ok);
        }

        /// <summary>
        /// ゲストの回収要求。自分が置いた物だけ通す。
        /// ⚠️ ゲスト側のUIでもボタンを伏せているが、所有者判定はここが最終防衛線。
        /// </summary>
        [Command(requiresAuthority = false)]
        void CmdGuestCollectObject(string uniqueId, int requestId, NetworkConnectionToClient sender = null)
        {
            if (RejectGuestEditDuringTerrainChange(sender, requestId)) return;
            // ⚠️ 屋内はゲストには見せるだけ。屋内に家具を置く・動かす・回収できるのは
            //    家の主（ホスト）だけという仕様なので、屋内担当へ来たゲスト要求は無条件で拒む。
            //    UI 側でも塞いでいるが、Command は改造クライアントから直接呼べるため、
            //    権限をコードで保証しているのはここだけになる。
            if (m_IsHouseInterior)
            {
                Debug.LogWarning(
                    "[PlanetNetworkSync] 屋内へのゲスト要求を拒否しました（屋内に置けるのは家の主だけです）。");
                TargetGuestRequestResult(sender, requestId, false);
                return;
            }

            PlanetCtrl planet = ResolvePlanet();
            ulong senderSteamId = NetworkSteamId.OfConnection(sender);
            bool ok = false;

            // ⚠️ uniqueId は信用できない入力（CmdGuestMoveObject と同じ理由で null 判定が要る）
            if (planet != null &&
                !string.IsNullOrEmpty(uniqueId) &&
                senderSteamId != 0UL &&
                m_PlacedOwners.TryGetValue(uniqueId, out ulong owner) &&
                owner == senderSteamId)
            {
                GameObject obj = planet.FindPlacedObject(uniqueId);

                // ⚠️ 中に人がいる家は回収させない。消すと中の人が「家が無いのに家の中にいる」
                //    状態になる（IsOccupiedHouse の注意書きを読むこと）。
                var collectArea = SpaceCasino.PlanetEnvironment.HomePlanet.HomePlanetActivityArea.ForPlanet(planet);
                if (collectArea != null && !collectArea.CanPlace(obj)) obj = null;
                if (IsOccupiedHouse(obj))
                {
                    Debug.LogWarning(
                        $"[PlanetNetworkSync] 家の中に人がいるためゲストの回収要求を拒否しました（UniqueId={uniqueId}）。");
                    obj = null;
                }

                if (obj != null)
                {
                    // OnPlacedObjectRemoved → RpcRemovePlacedObject で全員の画面から消える
                    planet.UnregisterPlacedObject(obj);
                    Destroy(obj);
                    // 即時セーブを呼ばない理由は CmdGuestMoveObject のコメントを参照
                    SaveManager.Instance?.MarkDirty();
                    NpcSpawnManager.Instance?.EvaluateAllNpcs();
                    ok = true;
                }
            }

            TargetGuestRequestResult(sender, requestId, ok);
        }

        [TargetRpc]
        void TargetGuestRequestResult(NetworkConnectionToClient target, int requestId, bool success)
        {
            // ⚠️ ここへ来た時点で「ホストが判断を返した」ことは確定している。false は必ず
            //    Rejected（ホスト側では何も起きていない）であって Unknown ではない。
            //    Unknown に丸めると、拒否された物を手元へ戻せなくなる。
            if (m_PendingRequests.TryGetValue(requestId, out var tcs))
                tcs.TrySetResult(success ? GuestRequestResult.Approved : GuestRequestResult.Rejected);
        }
    }
}
