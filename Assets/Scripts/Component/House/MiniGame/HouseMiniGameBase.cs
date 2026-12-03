using System.Collections.Generic;
using TextImport;
using UnityEngine;

namespace SpaceCasino.House
{
    /// <summary>
    /// 家の筐体（<see cref="HouseArcadeCabinet"/>）に載せるミニゲーム 1 本ぶんの共通の親。
    ///
    /// 筐体プレハブの中（ルートか子）に、これを継承したコンポーネントをゲームごとに 1 つ付け、
    /// 筐体の一覧（<c>HouseArcadeCabinet.m_Games</c>）に並べる。筐体を起動するとゲーム選択メニューが
    /// 映り、選ばれたゲームの <see cref="OnOpened"/> が呼ばれる。
    /// 起動・終了・カメラ操作の停止と復帰・カーソル・レティクル・ESC 離脱・二重起動の防止は
    /// すべて <see cref="HouseMiniGameHost"/> が受け持つ。派生クラスが書くのは
    /// 「画面を出す（<see cref="OnOpened"/>）」「画面を畳む（<see cref="OnClosed"/>）」だけにすること。
    /// 画面の土台は <see cref="HouseMiniGameScreenCanvas"/> を使う（投影合わせと走査線を自前で持たない）。
    ///
    /// ⚠️ 個々のゲームで <c>DisableCameraControlForGameplayUi</c> や <c>Cursor</c> を直接触らないこと。
    ///    復帰の抜けはゲームの数だけ増える。共通の枠を 1 つ通すためにこの親がある。
    /// ⚠️ インタラクトの対象は筐体であってゲームではない。ゲームは <c>ICasinoInteractable</c> を
    ///    実装しないこと（筐体 1 台に複数のゲームを載せるので、当たり判定の持ち主は 1 つにする）。
    /// ⚠️ <c>DisallowMultipleComponent</c> は付けない。1 つの GameObject に複数のゲームを載せてよい。
    /// </summary>
    public abstract class HouseMiniGameBase : MonoBehaviour
    {
        /// <summary>
        /// この ゲームが載っている筐体。同じ GameObject か親を辿って見つける。
        /// 筐体の外に置かれたゲームは null（メニューに並ばず、遊べない）。
        /// </summary>
        public HouseArcadeCabinet Cabinet
        {
            get
            {
                if (m_Cabinet == null) m_Cabinet = GetComponentInParent<HouseArcadeCabinet>(true);
                return m_Cabinet;
            }
        }

        private HouseArcadeCabinet m_Cabinet;

        /// <summary>
        /// ゲーム画面を映す面（筐体のもの）。無ければ null で、そのときは全画面UIに倒す。
        ///
        /// ⚠️ 名前を <c>Screen</c> にしないこと。<see cref="UnityEngine.Screen"/> を隠してしまい、
        ///    このクラスと派生クラスの中で <c>Screen.width</c> が静かに別物を指すようになる。
        /// </summary>
        public HouseMiniGameScreen ScreenSurface => Cabinet != null ? Cabinet.ScreenSurface : null;

        /// <summary>
        /// ゲームの識別子（<see cref="TerminalId"/>）→ 実体。マルチプレイの同期がどのゲーム宛かを引くのに使う。
        ///
        /// ⚠️ <see cref="PaintableCanvas"/> の登録簿と同じ理由で <c>Start</c> で登録する。
        ///    <c>Awake</c> では建築物の復元が UniqueId を確定させる前に走ることがある。
        /// </summary>
        private static readonly Dictionary<string, HouseMiniGameBase> s_Registry = new();

        /// <summary>識別子から実体を引く。破棄済み（fake-null）は取り除いてから返す。</summary>
        public static bool TryResolve(string terminalId, out HouseMiniGameBase game)
        {
            game = null;
            if (string.IsNullOrEmpty(terminalId)) return false;
            if (!s_Registry.TryGetValue(terminalId, out HouseMiniGameBase found)) return false;

            // Unity の破棄済みオブジェクトは C# の null ではないため、== で判定して掃除する
            if (found == null)
            {
                s_Registry.Remove(terminalId);
                return false;
            }

            game = found;
            return true;
        }

        /// <summary>
        /// 登録済みの筐体を控えに写して返す（切断処理の総なめ用）。
        /// ⚠️ 登録簿そのものを返さないこと。回している最中に筐体が破棄されると
        ///    <c>InvalidOperationException</c> で切断処理が途中で止まる。
        /// </summary>
        public static List<HouseMiniGameBase> SnapshotRegistered()
        {
            var list = new List<HouseMiniGameBase>(s_Registry.Count);
            foreach (HouseMiniGameBase game in s_Registry.Values)
            {
                if (game != null) list.Add(game);
            }
            return list;
        }

        /// <summary>
        /// このゲームの識別子。マルチプレイのセッションの鍵になる。
        /// 「筐体の識別子#ゲーム番号」（<see cref="ComposeTerminalId"/>）で、同じ筐体に載った
        /// ゲームどうしが別のセッションになる。
        ///
        /// ⚠️ 筐体の識別子は建築物の <see cref="PlacedObjectMarker.UniqueId"/>（惑星・ネットワーク・
        ///    セーブで共通）なので、ホストとゲストで同じ値になる。マーカーが無い筐体
        ///    （シーンに直置きした試作品など）はローカル専用になる。
        /// ⚠️ 筐体の外に置かれたゲームは登録されない（null のまま）。
        /// </summary>
        public string TerminalId { get; private set; }

        /// <summary>
        /// ゲームの識別子。ハイスコアとトロフィーの記録に使うので、
        /// <b>一度決めたら変えないこと</b>（変えると既存の記録が別のゲームの物として読まれる）。
        /// 同じ筐体の中で重複させないこと（<see cref="TerminalId"/> が衝突する）。
        /// </summary>
        public abstract int GameId { get; }

        /// <summary>このゲームの表示名。</summary>
        public abstract string GetTitle(LocalizationLanguage language);

        /// <summary>
        /// ゲーム選択メニューで題名の下に添える一行（種類・人数など）。無ければ null。
        /// </summary>
        public virtual string GetSummary(LocalizationLanguage language) => null;

        /// <summary>いまこのゲームが筐体の画面に出ているか。</summary>
        public bool IsOpen => HouseMiniGameHost.ActiveGame == this;

        /// <summary>マーカーの無い筐体・筐体の外に置かれたときに 1 度だけ警告するための控え。</summary>
        private bool m_WarnedUnregistered;

        /// <summary>
        /// 筐体の識別子とゲーム番号から、このゲームの識別子を組む。
        /// ⚠️ ホストとゲストの両方がこの式で組む。書式を変えると相手と鍵が合わなくなる。
        /// </summary>
        public static string ComposeTerminalId(string cabinetId, int gameId) => $"{cabinetId}#{gameId}";

        protected virtual void Awake()
        {
            // 筐体は Awake の時点で確定させておく（親を辿るだけなので復元の順序に依らない）
            _ = Cabinet;
        }

        protected virtual void Start()
        {
            RegisterSelf();
        }

        protected virtual void OnDestroy()
        {
            // ⚠️ 遊んでいる最中に破棄されると OnClosed を通らず、カメラ操作の凍結と
            //    レティクルの非表示が残る。マルチプレイで他プレイヤーに筐体を回収された、
            //    惑星の配置物が組み直された、といった経路で実際に踏む。
            //    ゲームだけ消えて筐体が残ることは無いので、筐体ごと閉じる。
            if (IsOpen) HouseMiniGameHost.Close();

            if (!string.IsNullOrEmpty(TerminalId)
                && s_Registry.TryGetValue(TerminalId, out HouseMiniGameBase registered)
                && registered == this)
            {
                s_Registry.Remove(TerminalId);
            }
        }

        /// <summary>
        /// 登録簿へ自分を載せる。建築物の復元・リモートからの配置が UniqueId を
        /// 確定させたあとに呼ぶ（<see cref="Start"/> から自動で呼ばれる）。
        /// </summary>
        public void RegisterSelf()
        {
            string id = ResolveTerminalId();
            if (string.IsNullOrEmpty(id)) return;

            // 置き直しで ID が変わった場合に古い鍵を残さない
            if (!string.IsNullOrEmpty(TerminalId) && TerminalId != id
                && s_Registry.TryGetValue(TerminalId, out HouseMiniGameBase old) && old == this)
            {
                s_Registry.Remove(TerminalId);
            }

            TerminalId = id;
            s_Registry[id] = this;
        }

        private string ResolveTerminalId()
        {
            HouseArcadeCabinet cabinet = Cabinet;

            // ⚠️ 筐体の一覧に載っていないゲーム（GameId の重複で外された・Inspector の一覧から漏れた）は
            //    登録しない。登録すると、メニューに出ていないゲームへ同期の宛先が寄り、
            //    選んだゲームの操作が別のゲームへ流れる。一覧と登録簿は必ず同じ判定にする。
            bool listed = cabinet != null && cabinet.IsListed(this);
            string cabinetId = listed ? cabinet.ResolveTerminalId() : null;

            if (!string.IsNullOrEmpty(cabinetId)) return ComposeTerminalId(cabinetId, GameId);

            if (!m_WarnedUnregistered)
            {
                m_WarnedUnregistered = true;
                if (cabinet == null)
                {
                    Debug.LogWarning(
                        $"[HouseMiniGame] {name} は筐体（HouseArcadeCabinet）の中にありません。メニューに並ばず、遊べません。", this);
                }
                else if (!listed)
                {
                    Debug.LogWarning(
                        $"[HouseMiniGame] {name} は筐体 {cabinet.name} の一覧に載っていません（GameId={GameId} の重複か、一覧からの漏れ）。"
                        + "メニューに並ばず、同期の登録もしません。", this);
                }
                else
                {
                    Debug.LogWarning(
                        $"[HouseMiniGame] {name} の筐体に PlacedObjectMarker がありません。" +
                        "マルチプレイでは相手と同じ筐体として扱えないため、ローカル専用になります。", this);
                }
            }

            return null;
        }

        /// <summary>
        /// 画面を出す。<see cref="HouseMiniGameHost"/> がカメラとカーソルを押さえたあとに呼ばれる。
        /// </summary>
        protected internal abstract void OnOpened();

        /// <summary>
        /// 画面を畳む。筐体を閉じるとき（<see cref="HouseMiniGameHost"/> がカメラとカーソルを戻す<b>前</b>）と、
        /// ESC／「やめる」でゲーム選択メニューへ戻るとき（カメラはそのまま）の両方で呼ばれる。
        ///
        /// ⚠️ ここで例外を投げてもホスト側は復帰を最後まで通す。逆に、ここでカメラや
        ///    カーソルを触らないこと（ホストが戻すので二重になる）。
        /// </summary>
        protected internal abstract void OnClosed();

        /// <summary>
        /// 画面の操作を受け付けるかを切り替える。カメラが寄り切るまでの間 false にされる。
        ///
        /// ⚠️ これを実装しないと、筐体を叩いた左クリックがそのままゲームのコマンドに化ける。
        ///    <see cref="PaintableCanvas"/> が同じ穴を踏んで、カメラ寄せの間の描画を
        ///    無効化する処理を持っている。
        /// </summary>
        protected internal virtual void SetInteractable(bool interactable) { }

        // ------------------------------------------------------------------
        // マルチプレイ（サーバー側で呼ばれる）
        //
        // ⚠️ ここに Mirror の型を持ち込まないこと。相手は SteamID で表す。
        //    <see cref="Network.HouseMiniGameNetworkSync"/> が接続から SteamID を解決して渡す。
        // ⚠️ 実装は「権威を持つ側の処理」であり、ゲストでは呼ばれない。
        // ------------------------------------------------------------------

        /// <summary>
        /// 参加要求を受けた。<b>受理したか</b>を返すこと。
        /// 受理しなかったときの扱いは <see cref="ServerHandleCommand"/> と同じ。
        /// </summary>
        protected internal virtual bool ServerHandleJoin(ulong steamId, string displayName) => false;

        /// <summary>離脱要求を受けた。</summary>
        protected internal virtual void ServerHandleLeave(ulong steamId) { }

        /// <summary>
        /// 開始要求を受けた。<b>受理したか</b>を返すこと。
        /// 受理しなかったときの扱いは <see cref="ServerHandleCommand"/> と同じ。
        /// </summary>
        protected internal virtual bool ServerHandleStart(ulong steamId) => false;

        /// <summary>
        /// コマンドを受けた。<b>受理したか</b>を返すこと。
        ///
        /// ⚠️ <paramref name="command"/> も <paramref name="target"/> も相手が名乗った値である。
        ///    範囲と生死をゲーム側で必ず確かめること。
        /// ⚠️ 受理しなかったときに全員へ配り直さないこと。送り主だけが困っているので、
        ///    送り主にだけ返せばよい（呼び出し側がそうする）。全員へ配ると、
        ///    1 人が無効な値を連打するだけで全員分の配信を起こせてしまう。
        ///
        /// ⚠️ 「送り主には必ず返る」とまでは保証していない。送り直しに使う
        ///    <see cref="ServerSendStateTo"/> は、送るべき盤面が無ければ何も送らない。
        ///    筐体が登録簿から消えていて呼び出しがここへ届かない経路もある。
        ///    最後の受け皿はクライアント側の見張り（銀河開拓記なら
        ///    <c>GalaxyPioneerUI.WatchSubmitAsync</c> の 5 秒）であり、ここでの送り直しは
        ///    「その 5 秒を待たせない」ための短絡と考えること。<b>見張りを外さないこと。</b>
        /// </summary>
        protected internal virtual bool ServerHandleCommand(ulong steamId, int command, int target) => false;

        /// <summary>
        /// 「もういちど」を受けた。<b>受理したか</b>を返すこと。
        /// 受理しなかったときの扱いは <see cref="ServerHandleCommand"/> と同じ。
        /// </summary>
        protected internal virtual bool ServerHandlePlayAgain(ulong steamId) => false;

        /// <summary>
        /// 接続が切れた。<see cref="ServerHandleLeave"/> と同じ後始末をするのが基本だが、
        /// 「その人が居るかどうか」を先に見て、無関係な筐体が反応しないようにすること。
        /// </summary>
        protected internal virtual void ServerHandleDisconnect(ulong steamId) { }

        /// <summary>
        /// いまの状態をその 1 人へ送り直す。あとから画面を開いた人のために使う。
        /// </summary>
        protected internal virtual void ServerSendStateTo(int connectionId) { }
    }
}
