using Mirror;

namespace SpaceCasino.Network
{
    /// <summary>
    /// SteamID の解決を一元化するヘルパ。
    /// ローカル1台テスト（LocalNetConfig の合成ID）・ホスト自身のローカル接続・実Steam接続の
    /// 全経路をここに集約する。各所で判断ロジックをコピペせず、必ず本クラスを経由すること。
    /// </summary>
    public static class NetworkSteamId
    {
        /// <summary>
        /// ローカルプレイヤー自身の SteamID を返す（クライアント側で使う）。
        /// ローカルテスト時は役割に応じた合成ID、実Steam時は自分の SteamID、未解決は 0。
        /// </summary>
        public static ulong Local
        {
            get
            {
                if (LocalNetConfig.IsLocalMode)
                    return LocalNetConfig.IsLocalGuest
                        ? LocalNetConfig.LocalGuestSteamId
                        : LocalNetConfig.LocalHostSteamId;

                return SteamBootstrap.Initialized ? Steamworks.SteamUser.GetSteamID().m_SteamID : 0;
            }
        }

        /// <summary>
        /// サーバー側で、指定接続の SteamID を返す。
        /// ホスト自身（ローカル接続 / null）にも対応する。未解決は 0。
        /// </summary>
        public static ulong OfConnection(NetworkConnectionToClient conn)
        {
            // ホスト自身の Command は sender がローカル接続（または null）になる
            bool isLocalConnection = conn is LocalConnectionToClient || conn == null;

            if (LocalNetConfig.IsLocalMode)
            {
                if (LocalNetConfig.IsIsolatedTest && !isLocalConnection)
                    return conn.authenticationData is ulong verifiedId ? verifiedId : 0;
                return isLocalConnection
                    ? LocalNetConfig.LocalHostSteamId
                    : LocalNetConfig.LocalGuestSteamId;
            }

            if (isLocalConnection)
                return SteamBootstrap.Initialized ? Steamworks.SteamUser.GetSteamID().m_SteamID : 0;

            return ulong.TryParse(conn.address, out ulong id) ? id : 0;
        }
    }
}
