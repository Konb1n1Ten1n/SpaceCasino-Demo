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
    /// <summary>筐体の起動、ローカルCPU戦、同じホスト内での対人戦をつなぐ。</summary>
    public sealed class DuelCrownGame : HouseMiniGameBase
    {
        [Header("画面の背景")]
        [Tooltip("遠い層から順に並べる。未設定なら暗い背景のみ表示する")]
        [SerializeField] private Texture2D[] m_BackgroundLayers;
        public Texture2D[] BackgroundLayers => m_BackgroundLayers;

        public const int GAME_ID = 2;
        public override int GameId => GAME_ID;
        public override string GetTitle(LocalizationLanguage language) => "DuelCrown";
        public override string GetSummary(LocalizationLanguage language) => DuelCrownText.Summary(language);

        private DuelCrownBattle m_LocalBattle;
        private DuelCrownBattle m_OnlineBattle;
        private DuelCrownUI m_UI;
        private DuelCrownState m_State;
        private bool m_HasState;
        private ulong m_CpuPlayerId;
        private CancellationTokenSource m_RequestCts;
        public bool OnlineMode { get; private set; }
        public bool CanPlayOnline => HouseMiniGameNetworkSync.Active && NetworkSteamId.Local != 0;
        public bool HasState => m_HasState;
        public DuelCrownState State => m_State;

        private void OnEnable() => MultiplayerSession.OnSessionEnded += HandleSessionEnded;
        private void OnDisable() => MultiplayerSession.OnSessionEnded -= HandleSessionEnded;

        private void HandleSessionEnded(MultiplayerDisconnectReason reason, bool wasGuest)
        {
            CancelRequest();
            m_OnlineBattle = null;
            m_LocalBattle = null;
            m_HasState = false;
            OnlineMode = false;
        }

        protected internal override void OnOpened()
        {
            m_HasState = false;
            OnlineMode = false;
            m_UI = DuelCrownUI.Create(this);
        }

        protected internal override void SetInteractable(bool interactable) => m_UI?.SetInteractable(interactable);

        protected internal override void OnClosed()
        {
            LeaveOnline();
            CancelRequest();
            m_LocalBattle = null;
            m_HasState = false;
            if (m_UI != null) m_UI.Dispose();
            m_UI = null;
        }

        protected override void OnDestroy()
        {
            CancelRequest();
            base.OnDestroy();
        }

        public void ShowTitle()
        {
            LeaveOnline();
            CancelRequest();
            m_LocalBattle = null;
            m_HasState = false;
            m_UI?.RenderTitle();
        }

        public void StartCpu()
        {
            LeaveOnline();
            CancelRequest();
            m_LocalBattle = new DuelCrownBattle(UnityEngine.Random.Range(0, int.MaxValue));
            m_CpuPlayerId = NetworkSteamId.Local;
            m_LocalBattle.Join(m_CpuPlayerId, LocalName());
            m_LocalBattle.AddCpu();
            ApplyLocalState();
        }

        public void EnterOnline()
        {
            if (!CanPlayOnline) return;
            CancelRequest();
            OnlineMode = true;
            m_LocalBattle = null;
            m_HasState = false;
            m_UI?.RenderMessage(DuelCrownText.Connecting(m_UI.Language));
            AwaitResponse(() => HouseMiniGameNetworkSync.Instance?.SubmitJoin(TerminalId, LocalName()));
        }

        private void LeaveOnline()
        {
            if (!OnlineMode) return;
            OnlineMode = false;
            if (NetworkServer.active) ServerHandleLeave(NetworkSteamId.Local);
            else if (HouseMiniGameNetworkSync.Active) HouseMiniGameNetworkSync.Instance?.SubmitLeave(TerminalId);
        }

        public void RequestAction(DuelCrownAction action, int target = -1)
        {
            if (!m_HasState) return;
            int revision = m_State.Revision;
            if (!OnlineMode)
            {
                if (m_LocalBattle == null) return;
                m_LocalBattle.Submit(m_CpuPlayerId, revision, action, target);
                m_LocalBattle.AdvanceCpu();
                ApplyLocalState();
                return;
            }
            AwaitResponse(() => HouseMiniGameNetworkSync.Instance?.SubmitDuelCrownAction(
                TerminalId, revision, action, target));
        }

        public void RequestJoin()
        {
            if (OnlineMode) AwaitResponse(() => HouseMiniGameNetworkSync.Instance?.SubmitJoin(TerminalId, LocalName()));
        }

        public void RequestRefresh()
        {
            if (OnlineMode) AwaitResponse(() => HouseMiniGameNetworkSync.Instance?.RequestState(TerminalId));
        }

        private void ApplyLocalState()
        {
            m_State = m_LocalBattle.BuildState(m_CpuPlayerId);
            m_HasState = true;
            m_UI?.Render(m_State);
        }

        public void ApplyRemoteState(DuelCrownState state)
        {
            // 別モードや閉じた画面へ遅延応答を流さない。
            if (!OnlineMode || !IsOpen) return;
            CancelRequest();
            m_State = state;
            m_HasState = true;
            m_UI?.Render(state);
        }

        private void AwaitResponse(Action send)
        {
            CancelRequest();
            m_RequestCts = CancellationTokenSource.CreateLinkedTokenSource(this.GetCancellationTokenOnDestroy());
            CancellationToken token = m_RequestCts.Token;
            m_UI?.SetPending(true);
            send();
            WaitForResponseAsync(token).Forget();
        }

        private async UniTaskVoid WaitForResponseAsync(CancellationToken token)
        {
            // 応答が無い場合は再同期を試し、最後は操作可能な再試行画面へ戻す。
            for (int i = 0; i < 3; i++)
            {
                if (await UniTask.Delay(TimeSpan.FromSeconds(2), cancellationToken: token).SuppressCancellationThrow()) return;
                if (!OnlineMode || !IsOpen) return;
                if (i < 2) HouseMiniGameNetworkSync.Instance?.RequestState(TerminalId);
            }
            m_UI?.RenderConnectionFailure();
        }

        private void CancelRequest()
        {
            if (m_RequestCts == null) return;
            m_RequestCts.Cancel();
            m_RequestCts.Dispose();
            m_RequestCts = null;
        }

        private void EnsureOnlineBattle()
        {
            m_OnlineBattle ??= new DuelCrownBattle(UnityEngine.Random.Range(0, int.MaxValue));
        }

        private static bool IsConnectedPlayer(ulong id)
        {
            if (!NetworkServer.active || id == 0) return false;
            foreach (NetworkConnectionToClient conn in NetworkServer.connections.Values)
                if (conn != null && conn.isAuthenticated && NetworkSteamId.OfConnection(conn) == id) return true;
            return false;
        }

        protected internal override bool ServerHandleJoin(ulong steamId, string displayName)
        {
            if (!IsConnectedPlayer(steamId)) return false;
            EnsureOnlineBattle();
            if (!m_OnlineBattle.Join(steamId, displayName)) return false;
            PublishOnline();
            return true;
        }

        /// <summary>接続本人の識別子と段階番号を検証してから、カード選択を受理する。</summary>
        public bool ServerHandleAction(ulong steamId, int revision, DuelCrownAction action, int target)
        {
            if (!IsConnectedPlayer(steamId) || m_OnlineBattle == null) return false;
            if (!m_OnlineBattle.Submit(steamId, revision, action, target)) return false;
            PublishOnline();
            return true;
        }

        protected internal override void ServerHandleLeave(ulong steamId)
        {
            if (!NetworkServer.active || m_OnlineBattle == null || !m_OnlineBattle.Leave(steamId)) return;
            PublishOnline();
        }

        protected internal override void ServerHandleDisconnect(ulong steamId) => ServerHandleLeave(steamId);

        protected internal override void ServerSendStateTo(int connectionId)
        {
            if (!NetworkServer.active) return;
            if (!NetworkServer.connections.TryGetValue(connectionId, out NetworkConnectionToClient conn)
                || conn == null || !conn.isAuthenticated) return;
            ulong viewer = NetworkSteamId.OfConnection(conn);
            if (viewer == 0) return;
            EnsureOnlineBattle();
            HouseMiniGameNetworkSync.Instance?.SendDuelCrownStateTo(connectionId, TerminalId,
                m_OnlineBattle.BuildState(viewer));
        }

        private void PublishOnline()
        {
            if (!NetworkServer.active || m_OnlineBattle == null) return;
            // 共通の全体配信を使うと非公開の手札が漏れる。受取人別に状態を作る。
            foreach (int connectionId in NetworkServer.connections.Keys) ServerSendStateTo(connectionId);
        }

        private static string LocalName()
        {
            if (LocalNetConfig.IsLocalMode) return LocalNetConfig.GetLocalDisplayName(NetworkSteamId.Local);
            if (SteamBootstrap.Initialized) return SteamFriends.GetPersonaName();
            return "Player";
        }
    }
}
