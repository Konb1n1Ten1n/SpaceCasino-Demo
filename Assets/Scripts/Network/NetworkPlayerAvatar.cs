using Mirror;
using Steamworks;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// プレイヤーがいま滞在している場所。
    ///
    /// ⚠️ 数値は SyncVar としてそのまま流れるので、既存の値を振り直さないこと。
    /// ⚠️ 家の屋内はワールド上の約2万m先にある別の惑星なので、ここが
    ///    <see cref="HouseInterior"/> のあいだ、他の場所にいる人の画面ではその
    ///    アバターを隠す（隠さないと惑星の外へ飛んでいくように見える）。
    /// </summary>
    public enum PlayerLocation : byte
    {
        /// <summary>うさぎ星人の故郷。既存の値0〜2は動かさない。</summary>
        RabbitHomeworld = 3,
        /// <summary>ホーム惑星の地表。</summary>
        HomePlanet = 0,

        /// <summary>カジノ惑星の地表。</summary>
        CasinoPlanet = 1,

        /// <summary>ホストの家（ドローンステーション）の屋内。</summary>
        HouseInterior = 2,
        /// <summary>スネーゴンの惑星。既存の値0〜3は動かさない。</summary>
        SnagonHomeworld = 4,
        VisitHouseInterior = 5,
    }

    /// <summary>
    /// 各プレイヤーのドローンアバター。
    /// ローカル: 自分のカメラ位置へ毎フレーム追従（NetworkTransformが送信）。
    /// リモート: ドローンモデル＋Steam表示名ネームプレートを表示する。
    /// </summary>
    public class NetworkPlayerAvatar : NetworkBehaviour
    {
        [SerializeField, Tooltip("ドローンモデルのルート（ローカルプレイヤーでは非表示にする）")]
        GameObject m_ModelRoot;

        [SerializeField, Tooltip("World SpaceのネームプレートCanvas")]
        Canvas m_NamePlateCanvas;

        [SerializeField] TMP_Text m_NamePlateText;

        /// <summary>自分自身のアバター（OnStartLocalPlayerで設定）。セッション未参加時はnull</summary>
        public static NetworkPlayerAvatar LocalAvatar { get; private set; }

        /// <summary>全アバターの滞在惑星が変わったときに発火する（セッションHUDの表示更新用）</summary>
        public static event System.Action OnAnyPlanetLocationChanged;

        /// <summary>参加者のID・名前・滞在場所・色のいずれかが変わったときに発火する。</summary>
        public static event System.Action OnAnyRosterChanged;

        [SyncVar(hook = nameof(OnSteamIdChanged))]
        ulong m_SteamId;

        [SyncVar(hook = nameof(OnLocationChanged))]
        PlayerLocation m_Location;

        [SyncVar(hook = nameof(OnColorIndexChanged))]
        sbyte m_ColorIndex = MultiplayerPlayerPalette.Unassigned;

        /// <summary>
        /// 屋内にいるとき、入室に使った入口（家）の UniqueId。屋外では空。
        /// ⚠️ 屋内は1部屋しかなく、どの家からも同じ部屋へ入る。これが無いと
        ///    「誰かが屋内にいる」だけで惑星上の全部の家がロックされる。
        /// </summary>
        [SyncVar(hook = nameof(OnHouseKeyChanged))]
        string m_HouseEntranceUniqueId = string.Empty;

        public string VisitHouseKey => m_Location == PlayerLocation.VisitHouseInterior ? m_HouseEntranceUniqueId : string.Empty;

        public ulong SteamId => m_SteamId;

        /// <summary>クライアント上で参加者一覧へ載せてよい生存中のアバターか。</summary>
        public bool IsRosterActive { get; private set; }

        /// <summary>サーバーが割り当てた固定色番号。同期前は -1。</summary>
        public int ColorIndex => m_ColorIndex;

        public Color PlayerColor => MultiplayerPlayerPalette.GetColorOrNeutral(m_ColorIndex);

        /// <summary>このプレイヤーがいま滞在している場所。</summary>
        public PlayerLocation Location => m_Location;

        Camera m_LocalCamera;
        Callback<PersonaStateChange_t> m_PersonaStateChange;

        [Server]
        public void ServerSetSteamId(ulong steamId)
        {
            m_SteamId = steamId;
        }

        [Server]
        public void ServerSetColorIndex(sbyte colorIndex)
        {
            m_ColorIndex = MultiplayerPlayerPalette.IsAssigned(colorIndex)
                ? colorIndex
                : MultiplayerPlayerPalette.Unassigned;
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            IsRosterActive = true;

            // MoveSpeed のローカル計算とシグナル購読はローカルプレイヤーのみ。
            // リモートアバターは NetworkAnimator の同期を受けるだけなので無効化する。
            if (m_ModelRoot != null &&
                m_ModelRoot.TryGetComponent(out PlayerDroneAnimatorCtrl droneAnimatorCtrl))
            {
                droneAnimatorCtrl.enabled = isLocalPlayer;
            }

            // ⚠️ 出現直後にも見え方を貼り直すこと。SyncVar の初期値は届いているが、
            //    フックは「変化したとき」しか走らないため、最初から別の場所にいる
            //    アバターは何もしないと見えたままになる。
            ApplyVisibilityForLocalViewer();

            // 出現直後にもHUD（メンバーリストの滞在場所表示）を更新させる
            OnAnyPlanetLocationChanged?.Invoke();
            OnAnyRosterChanged?.Invoke();
        }

        public override void OnStartLocalPlayer()
        {
            LocalAvatar = this;

            // 自分のアバターは自分には見せない（プレイヤー＝カメラのため）。
            // Animator（NetworkAnimator の送信元）を動かし続ける必要があるため、
            // SetActive(false) ではなくレンダラーのみ無効化する。
            if (m_ModelRoot != null)
            {
                foreach (Renderer r in m_ModelRoot.GetComponentsInChildren<Renderer>(true))
                    r.enabled = false;
            }
            if (m_NamePlateCanvas != null) m_NamePlateCanvas.gameObject.SetActive(false);

            // ⚠️ いまの滞在場所をここで送り直すこと。カジノ惑星や家の屋内にいる最中に
            //    ゲストが参加してくると、SyncVar の初期値（ホーム惑星）のまま配られ、
            //    相手の画面では 2万m 先のアバターが見えてしまう。
            PushLocalLocation();

            // 自分が出現した時点で、既に居るアバターの見え方を自分基準で貼り直す
            RefreshAllAvatarVisibility();
        }

        void Start()
        {
            if (SteamBootstrap.Initialized)
                m_PersonaStateChange = Callback<PersonaStateChange_t>.Create(OnPersonaStateChange);
            RefreshNamePlate();
        }

        // カメラ追従とビルボードは描画直前に行う必要があるため、規約の例外としてLateUpdateを使用する
        void LateUpdate()
        {
            if (isLocalPlayer)
            {
                if (m_LocalCamera == null) m_LocalCamera = Camera.main;
                if (m_LocalCamera == null) return;

                // ローカル: 自分のカメラリグへ追従（この座標をNetworkTransformが送信する）
                transform.SetPositionAndRotation(
                    m_LocalCamera.transform.position, m_LocalCamera.transform.rotation);
            }
            else if (m_NamePlateCanvas != null && m_NamePlateCanvas.isActiveAndEnabled)
            {
                // 着席・離席で切り替わる描画中のカメラに名札の向きを合わせる。
                Camera viewingCamera = Camera.main;
                if (viewingCamera != null)
                    m_NamePlateCanvas.transform.rotation = viewingCamera.transform.rotation;
            }
        }

        void OnSteamIdChanged(ulong oldValue, ulong newValue)
        {
            RefreshNamePlate();
            OnAnyRosterChanged?.Invoke();
        }

        void OnColorIndexChanged(sbyte oldValue, sbyte newValue)
        {
            OnAnyRosterChanged?.Invoke();
        }

        void RefreshNamePlate()
        {
            if (m_NamePlateText == null || m_SteamId == 0) return;

            // ローカルテスト: Steam未初期化のため合成名を表示する
            if (LocalNetConfig.IsLocalMode)
            {
                m_NamePlateText.text = LocalNetConfig.GetLocalDisplayName(m_SteamId);
                return;
            }

            if (!SteamBootstrap.Initialized) return;

            CSteamID id = new CSteamID(m_SteamId);
            // 未知ユーザーは情報取得を要求し、PersonaStateChange_tコールバックで再反映する
            SteamFriends.RequestUserInformation(id, true);
            m_NamePlateText.text = SteamFriends.GetFriendPersonaName(id);
        }

        void OnPersonaStateChange(PersonaStateChange_t param)
        {
            if (param.m_ulSteamID == m_SteamId)
            {
                RefreshNamePlate();
                OnAnyRosterChanged?.Invoke();
            }
        }

        /// <summary>
        /// ローカルプレイヤーの滞在場所をサーバーへ通知する
        /// （惑星間移動の完了時と、家の屋内へ入った／出たときに呼ぶ）。
        /// </summary>
        [Command]
        public void CmdSetLocation(PlayerLocation location, string houseEntranceUniqueId)
        {
            if (location == PlayerLocation.VisitHouseInterior &&
                SpaceCasino.VisitHouses.VisitHouseCatalog.Load()?.Find(houseEntranceUniqueId) == null) return;
            m_Location = location;

            // ⚠️ Mirror は長さ0の文字列を null として復元する。null のまま SyncVar へ入れて
            //    比較に使うと NullReferenceException になりうるので、必ず空文字へ丸める。
            m_HouseEntranceUniqueId = location == PlayerLocation.HouseInterior || location == PlayerLocation.VisitHouseInterior
                ? (houseEntranceUniqueId ?? string.Empty)
                : string.Empty;
        }

        /// <summary>
        /// ローカルプレイヤーの滞在場所を、いまの UI の状態から解決してサーバーへ送り直す。
        ///
        /// ⚠️ セッション確立時にも必ず呼ぶこと。SyncVar の初期値は
        ///    <see cref="PlayerLocation.HomePlanet"/> なので、カジノ惑星や家の屋内にいる最中に
        ///    ゲストが参加してくると、相手の画面ではホーム惑星に居ることになり、
        ///    2万m先のアバターがそのまま見えてしまう。
        /// </summary>
        public static void PushLocalLocation()
        {
            if (LocalAvatar == null) return;

            UIcanvasCtrl ui = CameraManager.Instance != null ? CameraManager.Instance.UICanvasCtrl : null;
            if (ui == null) return;

            PlayerLocation location = ui.IsInsideVisitHouse ? PlayerLocation.VisitHouseInterior : ui.IsInsideHouse
                ? PlayerLocation.HouseInterior
                : ui.CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.SnagonHomeworld
                    ? PlayerLocation.SnagonHomeworld
                : ui.CurrentPlanetId == SpaceCasino.RabbitHomeworld.GamePlanetId.RabbitHomeworld
                    ? PlayerLocation.RabbitHomeworld
                    : ui.IsAtCasinoPlanet ? PlayerLocation.CasinoPlanet : PlayerLocation.HomePlanet;

            string entranceUniqueId = ui.IsInsideVisitHouse ? ui.CurrentVisitHouseKey : HouseInteriorCtrl.Current != null
                ? HouseInteriorCtrl.Current.CurrentEntranceUniqueId
                : null;

            LocalAvatar.CmdSetLocation(location, entranceUniqueId ?? string.Empty);
        }

        /// <summary>
        /// その家（入口の UniqueId）の屋内にいるプレイヤーが1人でもいるか（自分を含む）。
        /// ホストが「家の中に人がいるあいだは家を動かさせない」判定に使う。
        ///
        /// ⚠️ セッション中の判定にしか使えない。ソロでは呼び出し側が
        ///    <c>HouseInteriorCtrl.IsHouseOccupied</c> を使うこと。
        /// ⚠️ 入口が空（どの家か不明）の在室者は「全部の家に居る」ものとして扱う。
        ///    理由は HouseInteriorCtrl.IsHouseOccupied の注意書きを読むこと。
        /// </summary>
        public static bool IsAnyPlayerInsideHouse(string entranceUniqueId)
        {
            // どの家を訊かれているのか分からない場合も、誰か1人でも屋内にいればロックする
            bool unknownHouse = string.IsNullOrEmpty(entranceUniqueId);

            foreach (NetworkPlayerAvatar avatar in
                FindObjectsByType<NetworkPlayerAvatar>(FindObjectsSortMode.None))
            {
                if (avatar.m_Location != PlayerLocation.HouseInterior) continue;
                if (unknownHouse) return true;
                if (string.IsNullOrEmpty(avatar.m_HouseEntranceUniqueId)) return true;
                if (avatar.m_HouseEntranceUniqueId == entranceUniqueId) return true;
            }

            return false;
        }

        void OnHouseKeyChanged(string oldValue, string newValue)
        {
            RefreshAllAvatarVisibility();
            OnAnyRosterChanged?.Invoke();
        }

        void OnLocationChanged(PlayerLocation oldValue, PlayerLocation newValue)
        {
            // ⚠️ 自分の滞在場所が変わったときも全員を評価し直すこと。見え方は
            //    「自分と同じ場所か」で決まるので、相手が動かなくても見え方は変わる。
            RefreshAllAvatarVisibility();
            OnAnyPlanetLocationChanged?.Invoke();
            OnAnyRosterChanged?.Invoke();
        }

        /// <summary>シーン上の全アバターの表示・非表示を、自分の滞在場所を基準に貼り直す。</summary>
        static void RefreshAllAvatarVisibility()
        {
            foreach (NetworkPlayerAvatar avatar in
                FindObjectsByType<NetworkPlayerAvatar>(FindObjectsSortMode.None))
            {
                avatar.ApplyVisibilityForLocalViewer();
            }
        }

        /// <summary>
        /// 自分の滞在場所を基準に、このアバターを見せるかどうかを反映する。
        ///
        /// ⚠️ <c>SetActive(false)</c> は使わないこと。NetworkAnimator の受信が止まり、
        ///    戻ってきたときに姿勢が飛ぶ。レンダラーとネームプレートだけを落とす。
        /// </summary>
        void ApplyVisibilityForLocalViewer()
        {
            // 自分のアバターは OnStartLocalPlayer で恒久的に隠してあるので触らない
            if (isLocalPlayer) return;

            bool visible = LocalAvatar == null || LocalAvatar.m_Location == m_Location;
            if (visible && m_Location == PlayerLocation.VisitHouseInterior)
                visible = LocalAvatar != null && !string.IsNullOrEmpty(VisitHouseKey) && VisitHouseKey == LocalAvatar.VisitHouseKey;

            if (m_ModelRoot != null)
            {
                foreach (Renderer r in m_ModelRoot.GetComponentsInChildren<Renderer>(true))
                    r.enabled = visible;
            }

            if (m_NamePlateCanvas != null) m_NamePlateCanvas.gameObject.SetActive(visible);
        }

        public override void OnStopClient()
        {
            // Mirror の破棄通知中は GameObject がまだ FindObjectsByType に含まれる。
            // 一覧更新より先に無効化し、ローカル試験で退出者を再収集しないようにする。
            IsRosterActive = false;
            base.OnStopClient();
            if (LocalAvatar == this)
                LocalAvatar = null;

            // ⚠️ 自分が抜けた場合はここで LocalAvatar が null になる。残ったアバターの
            //    見え方は「基準が無い＝全員見せる」へ戻す必要があるので貼り直す。
            RefreshAllAvatarVisibility();
            OnAnyPlanetLocationChanged?.Invoke();
            OnAnyRosterChanged?.Invoke();
        }
    }

    /// <summary>セッション参加者へ割り当てる、全端末共通の8色パレット。</summary>
    public static class MultiplayerPlayerPalette
    {
        public const int Capacity = 8;
        public const sbyte Unassigned = -1;

        // 色覚差があっても見分けやすく、暗いHUD上でも沈まない色を固定順で使う。
        static readonly Color32[] s_Colors =
        {
            new Color32( 86, 180, 233, 255),
            new Color32(230, 159,   0, 255),
            new Color32(  0, 158, 115, 255),
            new Color32(240, 228,  66, 255),
            new Color32(213,  94,   0, 255),
            new Color32(204, 121, 167, 255),
            new Color32(126, 211,  33, 255),
            new Color32(155, 110, 255, 255),
        };

        public static Color NeutralColor => new Color32(156, 166, 176, 255);

        public static bool IsAssigned(int colorIndex) => colorIndex >= 0 && colorIndex < Capacity;

        public static Color GetColorOrNeutral(int colorIndex) =>
            IsAssigned(colorIndex) ? s_Colors[colorIndex] : NeutralColor;

        /// <summary>使用中の番号を維持したまま、最小の空き番号を返す。</summary>
        public static sbyte FindFirstAvailable(IEnumerable<int> usedIndices)
        {
            bool[] used = new bool[Capacity];
            if (usedIndices != null)
            {
                foreach (int index in usedIndices)
                {
                    if (IsAssigned(index)) used[index] = true;
                }
            }

            for (sbyte index = 0; index < Capacity; index++)
            {
                if (!used[index]) return index;
            }

            return Unassigned;
        }
    }
}
