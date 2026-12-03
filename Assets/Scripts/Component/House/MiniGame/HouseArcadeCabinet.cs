using System.Collections.Generic;
using SpaceCasino.Network;
using UnityEngine;
using UnityEngine.Events;

namespace SpaceCasino.House
{
    /// <summary>
    /// 家の屋内に置く筐体そのもの。インタラクト・ディスプレイ面・搭載ゲームの一覧を持つ。
    ///
    /// 筐体を起動すると、まずディスプレイにゲーム選択メニュー（<see cref="HouseArcadeMenuUI"/>）が
    /// 映り、選んだゲーム（<see cref="HouseMiniGameBase"/> の派生）が同じ画面に立ち上がる。
    /// 起動・終了・カメラ寄せ・カーソル・レティクル・ESC・二重起動の防止は
    /// すべて <see cref="HouseMiniGameHost"/> が受け持つ。
    ///
    /// 筐体プレハブのルートに 1 つ付け、ゲームは同じプレハブの中（ルートか子）に
    /// 1 つずつコンポーネントとして載せる。<see cref="m_Games"/> に並べた順が一覧の順になる。
    ///
    /// ⚠️ ゲームを足すときは、プレハブに派生コンポーネントを載せて <see cref="m_Games"/> に
    ///    並べるだけでよい。筐体・ホスト・同期には手を入れない。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class HouseArcadeCabinet : MonoBehaviour, ICasinoInteractable
    {
        [Header("インタラクト")]
        [Tooltip("狙ったときに出るプロンプトの対象名。書式（「遊ぶ {0}」）は UIcanvasCtrl 側が付ける")]
        [SerializeField] private string m_InteractionPrompt = "ゲーム機";

        [Header("ディスプレイ")]
        [Tooltip("ゲーム画面を映す面（筐体プレハブの ScreenAnchor）。"
               + "未設定なら全画面UIに倒し、カメラ寄せもしない")]
        [SerializeField] private HouseMiniGameScreen m_Screen;

        [Header("搭載ゲーム")]
        [Tooltip("一覧に並べる順に指定する。空なら、この筐体の子階層にある HouseMiniGameBase を上から拾う")]
        [SerializeField] private List<HouseMiniGameBase> m_Games = new();

        /// <summary>
        /// ゲーム画面を映す面。無ければ null で、そのときは全画面UIに倒す。
        ///
        /// ⚠️ 名前を <c>Screen</c> にしないこと。<see cref="UnityEngine.Screen"/> を隠してしまい、
        ///    <c>Screen.width</c> が静かに別物を指すようになる。
        /// </summary>
        public HouseMiniGameScreen ScreenSurface => m_Screen;

        // ---- ICasinoInteractable ----

        public GameObject Owner => gameObject;

        public string InteractionPrompt
        {
            get => m_InteractionPrompt;
            set => m_InteractionPrompt = value;
        }

        public UnityEvent InteractEvent { get; set; } = new UnityEvent();
        public UnityEvent ReleaseEvent { get; set; } = new UnityEvent();

        /// <summary>
        /// この筐体の識別子。搭載ゲームはこれに自分の番号を足して自分の識別子にする
        /// （<see cref="HouseMiniGameBase.ComposeTerminalId"/>）。
        ///
        /// ⚠️ 建築物の <see cref="PlacedObjectMarker.UniqueId"/> を使うこと。あれは惑星・ネットワーク・
        ///    セーブで共通の識別子なので、ホストとゲストで同じ値になる。マーカーが無い筐体
        ///    （シーンに直置きした試作品など）はローカル専用になる。
        /// </summary>
        public string TerminalId { get; private set; }

        /// <summary>いまこの筐体を開いているか（メニューかゲームのどちらかが映っている）。</summary>
        public bool IsOpen => HouseMiniGameHost.ActiveCabinet == this;

        private readonly List<HouseMiniGameBase> m_ResolvedGames = new();
        private bool m_GamesResolved;

        private PlacedObjectMarker m_Marker;

        /// <summary>マーカーが無かったときに 1 度だけ警告するための控え。</summary>
        private bool m_WarnedMissingMarker;

        /// <summary>
        /// 一覧に並べるゲーム（並び順つき）。初回に <see cref="RefreshGames"/> で確定する。
        /// ⚠️ 返すのは控えで、ゲームを実行時に足したら <see cref="RefreshGames"/> を呼び直すこと。
        /// </summary>
        public IReadOnlyList<HouseMiniGameBase> Games
        {
            get
            {
                if (!m_GamesResolved) RefreshGames();
                return m_ResolvedGames;
            }
        }

        /// <summary>
        /// 搭載ゲームの一覧を組み直す。Inspector の並びを優先し、空なら子階層から拾う。
        ///
        /// ⚠️ 同じ <see cref="HouseMiniGameBase.GameId"/> が 2 つあったら、<b>先に並んだ方だけ</b>を残す。
        ///    識別子（筐体ID#GameId）が衝突するので、両方残すと「メニューで選んだ方」と
        ///    「同期の宛先（登録簿に載った方）」が食い違い、操作が別のゲームへ流れる。
        ///    登録簿側も同じ判定（<see cref="IsListed"/>）で外すので、一覧に無いゲームは登録もされない。
        ///    番号の重複は設定ミスなので、警告を見たら番号を分けること。
        /// </summary>
        public void RefreshGames()
        {
            m_GamesResolved = true;
            m_ResolvedGames.Clear();

            var candidates = new List<HouseMiniGameBase>();
            CollectFrom(candidates, m_Games);

            // Inspector が空（または全部 null）なら子階層から拾う。並びは Hierarchy の上から
            if (candidates.Count == 0)
            {
                CollectFrom(candidates, GetComponentsInChildren<HouseMiniGameBase>(true));
            }

            var seenIds = new HashSet<int>();
            for (int i = 0; i < candidates.Count; i++)
            {
                HouseMiniGameBase game = candidates[i];
                if (seenIds.Add(game.GameId))
                {
                    m_ResolvedGames.Add(game);
                    continue;
                }

                Debug.LogWarning(
                    $"[HouseArcadeCabinet] {name} に GameId={game.GameId} のゲームが 2 つ以上あります"
                    + $"（{game.name} は一覧に載せず、同期の登録もしません）。番号を分けてください。", this);
            }
        }

        /// <summary>
        /// そのゲームがこの筐体の一覧に載っているか。載っていないゲームは
        /// メニューに出ず、同期の登録簿にも載らない（<see cref="HouseMiniGameBase.RegisterSelf"/> が見る）。
        /// </summary>
        public bool IsListed(HouseMiniGameBase game)
        {
            if (game == null) return false;
            if (!m_GamesResolved) RefreshGames();
            return m_ResolvedGames.Contains(game);
        }

        private void CollectFrom(List<HouseMiniGameBase> into, IEnumerable<HouseMiniGameBase> source)
        {
            if (source == null) return;

            foreach (HouseMiniGameBase game in source)
            {
                if (game == null) continue;
                if (into.Contains(game)) continue;

                // 別の筐体に載っているゲームを参照していたら、その筐体の画面に出す術が無いので外す
                if (game.Cabinet != this)
                {
                    Debug.LogWarning(
                        $"[HouseArcadeCabinet] {name} の一覧にある {game.name} は別の筐体"
                        + $"（{(game.Cabinet != null ? game.Cabinet.name : "無し")}）のゲームです。外します。", this);
                    continue;
                }

                into.Add(game);
            }
        }

        /// <summary>
        /// セッションが終わった（切断・退出）。開いていれば筐体ごと畳む。
        ///
        /// ⚠️ ゲスト側の切断経路（<c>UIcanvasCtrl.OnMultiplayerSessionEnded</c>）は切断ダイアログを
        ///    出すだけで <see cref="HouseMiniGameHost.CloseActive"/> を呼ばない。以前は銀河開拓記が
        ///    自分の <c>IsOpen</c> で畳んでいたが、メニューを見ているあいだはどのゲームも開いていないので、
        ///    筐体が自分で畳む。ゲーム側の同名の処理と二重に走っても Close は 1 回しか効かない。
        /// </summary>
        private void HandleSessionEnded(MultiplayerDisconnectReason reason, bool wasGuest)
        {
            if (IsOpen) HouseMiniGameHost.Close();
        }

        private void Awake()
        {
            TryGetComponent(out m_Marker);
            InteractEvent.AddListener(Open);
        }

        private void OnEnable()
        {
            // ⚠️ ホストが落ちたらゲストの筐体は畳む。ゲーム側（GalaxyPioneerGame）も同じ購読を持つが、
            //    メニュー表示中はゲームが開いていないので、筐体としても畳む必要がある。
            MultiplayerSession.OnSessionEnded += HandleSessionEnded;
        }

        private void OnDisable()
        {
            MultiplayerSession.OnSessionEnded -= HandleSessionEnded;
        }

        private void Start()
        {
            // ⚠️ Awake では建築物の復元が UniqueId を確定させる前に走ることがある。
            //    搭載ゲームの登録も同じ理由で各ゲームの Start で行う。
            ResolveTerminalId();
        }

        private void OnDestroy()
        {
            // ⚠️ 遊んでいる最中に破棄されると OnClosed を通らず、カメラ操作の凍結と
            //    レティクルの非表示が残る。マルチプレイで他プレイヤーに筐体を回収された、
            //    惑星の配置物が組み直された、といった経路で実際に踏む。
            if (IsOpen) HouseMiniGameHost.Close();

            InteractEvent.RemoveListener(Open);
        }

        /// <summary>この筐体を開く（メニューが映る）。インタラクトから呼ばれる。</summary>
        public void Open()
        {
            HouseMiniGameHost.Open(this);
        }

        /// <summary>この筐体を閉じる。</summary>
        public void Close()
        {
            if (IsOpen) HouseMiniGameHost.Close();
        }

        /// <summary>
        /// 筐体の識別子を確定させて返す。マーカーが無ければ null（ローカル専用）。
        /// 搭載ゲームが自分の識別子を組むときにも呼ぶ。
        /// </summary>
        public string ResolveTerminalId()
        {
            if (m_Marker == null) TryGetComponent(out m_Marker);

            if (m_Marker != null)
            {
                // getter は未設定なら GUID を生成する
                string id = m_Marker.UniqueId;
                if (!string.IsNullOrEmpty(id))
                {
                    TerminalId = id;
                    return id;
                }
            }

            if (!m_WarnedMissingMarker)
            {
                m_WarnedMissingMarker = true;
                Debug.LogWarning(
                    $"[HouseArcadeCabinet] {name} に PlacedObjectMarker がありません。" +
                    "マルチプレイでは相手と同じ筐体として扱えないため、ローカル専用になります。", this);
            }

            return null;
        }
    }
}
