using System;
using UnityEngine;

namespace SpaceCasino.Network
{
    public enum MultiplayerRole
    {
        None,
        Host,
        Guest,
    }

    /// <summary>
    /// セッションが終わった理由。
    /// ⚠️ 文言そのものはここに持たない。UI 側で TextDataSO を引いて各言語へ変換する。
    /// </summary>
    public enum MultiplayerDisconnectReason
    {
        /// <summary>ホストとの接続が切れた（回線・ホストの終了・参加失敗）。</summary>
        HostDisconnected,

        /// <summary>ホストの惑星情報（地形シード）を受信できなかった。</summary>
        HostPlanetInfoTimeout,

        /// <summary>自分側の参加準備（セーブのロードなど）が終わらなかった。</summary>
        JoinPrepareTimeout,

        /// <summary>ホストの惑星の地形を再現できなかった。</summary>
        TerrainRegenerateFailed,
    }

    /// <summary>
    /// ゲスト参加の進行段階。ローディング表示の見出しと進捗率に使う。
    /// ⚠️ 並び順は実行順と一致させること（進捗率の範囲表と対応している）。
    /// </summary>
    public enum GuestJoinPhase
    {
        None,

        /// <summary>参加の準備（自分のセーブ・惑星の解決）</summary>
        Prepare,

        /// <summary>ホスト情報（地形シード）の受信</summary>
        ReceiveHostInfo,

        /// <summary>ホストの地形の生成</summary>
        GenerateTerrain,

        /// <summary>生成した地形の適用（コライダー・スナップ点・経路探索）</summary>
        ApplyTerrain,

        /// <summary>ホストの建築物の受信と配置</summary>
        ReceiveObjects,

        /// <summary>全部終わった</summary>
        Completed,
    }

    /// <summary>
    /// マルチプレイセッションの状態を保持する静的クラス（第1弾: 接続基盤）。
    /// SaveManager・BuildMode等のガード判定はここを参照する。
    /// </summary>
    public static class MultiplayerSession
    {
        /// <summary>
        /// 各段階が受け持つ進捗率の範囲。要素は <see cref="GuestJoinPhase"/> の並びと対応する。
        /// 地形の生成が一番長いので、そこへ大きく配分してある。
        /// </summary>
        private static readonly (float Start, float End)[] JoinPhaseRanges =
        {
            (0.00f, 0.00f), // None
            (0.00f, 0.15f), // Prepare
            (0.15f, 0.25f), // ReceiveHostInfo
            (0.25f, 0.85f), // GenerateTerrain
            (0.85f, 0.92f), // ApplyTerrain
            (0.92f, 1.00f), // ReceiveObjects
            (1.00f, 1.00f), // Completed
        };

        /// <summary>いま進行中のゲスト参加段階。</summary>
        public static GuestJoinPhase JoinPhase { get; private set; }

        /// <summary>ゲスト参加の全体進捗（0〜1）。</summary>
        public static float JoinProgress { get; private set; }

        /// <summary>ゲスト参加のローディング表示を開始してよいタイミングで発火する。</summary>
        public static event Action OnGuestJoinStarted;

        /// <summary>ゲスト参加の進行表示を開始する（ロビー入室直後に呼ぶ）。</summary>
        public static void BeginGuestJoinProgress()
        {
            JoinPhase = GuestJoinPhase.Prepare;
            JoinProgress = 0f;
            OnGuestJoinStarted?.Invoke();
        }

        /// <summary>
        /// ゲスト参加の進行を報告する。
        /// <paramref name="phaseRatio"/> はその段階の中での進み具合（0〜1）。
        /// ⚠️ 進捗は戻さない。段階の前後が入れ替わって届いても表示が巻き戻らないようにする。
        /// </summary>
        public static void ReportGuestJoinProgress(GuestJoinPhase phase, float phaseRatio)
        {
            int index = (int)phase;
            if (index < 0 || index >= JoinPhaseRanges.Length) return;

            (float start, float end) = JoinPhaseRanges[index];
            float progress = Mathf.Lerp(start, end, Mathf.Clamp01(phaseRatio));

            if (phase >= JoinPhase)
            {
                JoinPhase = phase;
            }

            if (progress > JoinProgress) JoinProgress = progress;
        }

        /// <summary>ゲスト参加の進行表示を完了させる。</summary>
        public static void CompleteGuestJoinProgress()
        {
            JoinPhase = GuestJoinPhase.Completed;
            JoinProgress = 1f;
        }

        /// <summary>進行表示の状態を初期化する。</summary>
        private static void ResetGuestJoinProgress()
        {
            JoinPhase = GuestJoinPhase.None;
            JoinProgress = 0f;
        }

        public static MultiplayerRole Role { get; private set; } = MultiplayerRole.None;
        public static ulong LobbyId { get; private set; }

        public static bool IsActive => Role != MultiplayerRole.None;
        public static bool IsHost => Role == MultiplayerRole.Host;
        public static bool IsGuest => Role == MultiplayerRole.Guest;

        /// <summary>
        /// 次の切断ダイアログに出す理由。未設定なら <see cref="MultiplayerDisconnectReason.HostDisconnected"/> を使う。
        /// ホストの地形を再現できずに自分から参加を打ち切るときなど、
        /// 「回線が切れた」以外の原因を伝えたい場合に設定する。
        /// </summary>
        public static MultiplayerDisconnectReason? PendingDisconnectReason { get; set; }

        /// <summary>ゲストのMirror接続が確立し、着地演出を開始してよいタイミングで発火する</summary>
        public static event Action OnGuestConnected;

        /// <summary>セッションが終了したときに発火する（reason, ゲストとして終了したか）</summary>
        public static event Action<MultiplayerDisconnectReason, bool> OnSessionEnded;

        public static void BeginHost(ulong lobbyId)
        {
            SpaceCasino.UI.TutorialCasino.RequestCancel();
            Role = MultiplayerRole.Host;
            SpaceCasino.UI.TutorialFlow.RefreshMiningPause();
            LobbyId = lobbyId;
            PendingDisconnectReason = null;
        }

        public static void BeginGuest(ulong lobbyId)
        {
            SpaceCasino.UI.TutorialCasino.RequestCancel();
            Role = MultiplayerRole.Guest;
            SpaceCasino.UI.TutorialFlow.RefreshMiningPause();
            LobbyId = lobbyId;

            // 前回の切断理由を持ち越さない（今回の切断で古い文言が出るのを防ぐ）
            PendingDisconnectReason = null;
        }

        public static void NotifyGuestConnected()
        {
            OnGuestConnected?.Invoke();
        }

        /// <summary>切断・退出によるセッション終了。状態リセット後にイベント発火する</summary>
        public static void NotifyDisconnected(MultiplayerDisconnectReason reason)
        {
            bool wasGuest = IsGuest;
            End();
            OnSessionEnded?.Invoke(reason, wasGuest);
        }

        public static void End()
        {
            Role = MultiplayerRole.None;
            LobbyId = 0;
            PendingDisconnectReason = null;
            ResetGuestJoinProgress();
            SpaceCasino.UI.TutorialFlow.RefreshMiningPause();
        }
    }
}
