using System;
using System.Linq;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>隔離したKCP試験だけの識別子交換。Steam認証には使用しない。</summary>
    public sealed class LocalTestAuthenticator : NetworkAuthenticator
    {
        public struct Request : NetworkMessage { public ulong id; public string token; }
        public struct Reply : NetworkMessage { public bool accepted; }

        public override void OnStartServer() => NetworkServer.RegisterHandler<Request>(Authenticate, false);
        public override void OnStopServer() => NetworkServer.UnregisterHandler<Request>();
        public override void OnStartClient() => NetworkClient.RegisterHandler<Reply>(Accepted, false);
        public override void OnStopClient() => NetworkClient.UnregisterHandler<Reply>();
        public override void OnClientAuthenticate() => NetworkClient.Send(new Request
        {
            id = NetworkSteamId.Local,
            token = LocalNetConfig.SessionToken
        });
        public override void OnServerAuthenticate(NetworkConnectionToClient connection) => WatchTimeout(connection).Forget();

        async UniTaskVoid WatchTimeout(NetworkConnectionToClient connection)
        {
            try
            {
                await UniTask.Delay(10000, cancellationToken: this.GetCancellationTokenOnDestroy());
                if (NetworkServer.active && !connection.isAuthenticated) ServerReject(connection);
            }
            catch (OperationCanceledException) { }
        }

        void Authenticate(NetworkConnectionToClient connection, Request request)
        {
            if (!LocalNetConfig.IsIsolatedTest || connection.isAuthenticated) { ServerReject(connection); return; }
            bool local = connection is LocalConnectionToClient;
            bool valid = request.token == LocalNetConfig.SessionToken && request.id != 0 &&
                (local ? request.id == LocalNetConfig.LocalHostSteamId : request.id != LocalNetConfig.LocalHostSteamId) &&
                !NetworkServer.connections.Values.Any(c => c != connection && c.authenticationData is ulong id && id == request.id);
            if (!valid) { ServerReject(connection); return; }
            connection.authenticationData = request.id;
            connection.Send(new Reply { accepted = true });
            ServerAccept(connection);
        }

        void Accepted(Reply reply)
        {
            if (reply.accepted && LocalNetConfig.IsIsolatedTest) ClientAccept();
            else ClientReject();
        }
    }
}
