using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>
    /// お絵描きキャンバスの描画操作をゲスト⇔ホスト間で同期する。
    /// 全操作は Command(requiresAuthority=false)→ClientRpc で全クライアントへ配信され、
    /// 各クライアントが PaintableCanvas.Apply* を実行する（ホスト権威・決定論リプレイ）。
    /// 遅参加者には現在の各キャンバスPNGをチャンク転送する。
    /// HomeScene の PlanetNetworkSync と同じ GameObject（NetworkIdentity付き）に付ける。
    /// </summary>
    public class PaintCanvasNetworkSync : NetworkBehaviour
    {
        public static PaintCanvasNetworkSync Instance { get; private set; }

        /// <summary>ネットワークセッション中か（未接続ソロなら false）。</summary>
        public static bool Active => Instance != null && NetworkClient.active;

        // PNGチャンク上限（Mirrorの1メッセージ上限に十分収まるサイズ）
        const int PNG_CHUNK_SIZE = 8000;

        // 遅参加時、対応する PaintableCanvas がまだ生成されていない場合の一時保管
        readonly Dictionary<string, List<byte>> m_PngAssembly = new();
        readonly Dictionary<string, byte[]> m_PendingPng = new();

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ================= 送信API（PaintableCanvas から呼ぶ） =================

        public void SubmitStrokeBegin(string canvasId, Color32 c, int radiusPx, bool eraser)
            => CmdStrokeBegin(canvasId, c.r, c.g, c.b, c.a, radiusPx, eraser);

        public void SubmitStrokePoints(string canvasId, Vector2[] uvs)
            => CmdStrokePoints(canvasId, uvs);

        public void SubmitClear(string canvasId) => CmdClear(canvasId);

        public void SubmitUndo(string canvasId) => CmdUndo(canvasId);

        // ================= 描画操作: Command → ClientRpc =================
        //
        // painterId は Command の送信元接続 (sender.connectionId) をサーバーが確定して付与する。
        // これにより複数の描画者が同じキャンバスに同時に描いても、各端末が描画者ごとに
        // ストローク状態（直前点・色・太さ）を分離でき、線が混ざらない。
        // また各 Rpc ハンドラでホスト（isServer）は MarkDirty し、ゲストの描画分も確実に保存対象へ載せる。

        [Command(requiresAuthority = false)]
        void CmdStrokeBegin(string canvasId, byte r, byte g, byte b, byte a, int radiusPx, bool eraser,
            NetworkConnectionToClient sender = null)
            => RpcStrokeBegin(canvasId, sender != null ? sender.connectionId : 0, r, g, b, a, radiusPx, eraser);

        [ClientRpc]
        void RpcStrokeBegin(string canvasId, int painterId, byte r, byte g, byte b, byte a, int radiusPx, bool eraser)
        {
            if (PaintableCanvas.TryResolve(canvasId, out var cv))
                cv.ApplyStrokeBegin(painterId, new Color32(r, g, b, a), radiusPx, eraser);
            MarkHostDirty();
        }

        [Command(requiresAuthority = false)]
        void CmdStrokePoints(string canvasId, Vector2[] uvs, NetworkConnectionToClient sender = null)
            => RpcStrokePoints(canvasId, sender != null ? sender.connectionId : 0, uvs);

        [ClientRpc]
        void RpcStrokePoints(string canvasId, int painterId, Vector2[] uvs)
        {
            if (PaintableCanvas.TryResolve(canvasId, out var cv))
                cv.ApplyStrokePoints(painterId, uvs);
            MarkHostDirty();
        }

        [Command(requiresAuthority = false)]
        void CmdClear(string canvasId) => RpcClear(canvasId);

        [ClientRpc]
        void RpcClear(string canvasId)
        {
            if (PaintableCanvas.TryResolve(canvasId, out var cv))
                cv.ApplyClear();
            MarkHostDirty();
        }

        [Command(requiresAuthority = false)]
        void CmdUndo(string canvasId) => RpcUndo(canvasId);

        [ClientRpc]
        void RpcUndo(string canvasId)
        {
            if (PaintableCanvas.TryResolve(canvasId, out var cv))
                cv.ApplyUndo();
            MarkHostDirty();
        }

        /// <summary>ホスト（＝セーブ権限）側でのみ描画結果をダーティ化する。ゲストが描いた分も保存対象へ載る。</summary>
        void MarkHostDirty()
        {
            if (isServer)
                SaveManager.Instance?.MarkDirty();
        }

        // ================= 遅参加者向けPNGスナップショット =================

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (!isServer)
                CmdRequestCanvasSnapshots();
        }

        [Command(requiresAuthority = false)]
        void CmdRequestCanvasSnapshots(NetworkConnectionToClient sender = null)
        {
            ServerSendCanvasSnapshotsAsync(sender).Forget();
        }

        [Server]
        async UniTaskVoid ServerSendCanvasSnapshotsAsync(NetworkConnectionToClient conn)
        {
            // ホスト側の惑星復元完了を待つ（キャンバス実体が揃うまで）
            await UniTask.WaitUntil(
                () => SaveManager.Instance != null && SaveManager.Instance.IsLoadCompleted,
                cancellationToken: this.GetCancellationTokenOnDestroy());

            foreach (var kv in PaintableCanvas.Registry)
            {
                string id = kv.Key;
                PaintableCanvas cv = kv.Value;
                if (cv == null) continue;

                byte[] png = cv.ExportPngBytes();
                if (png == null || png.Length == 0) continue;

                int total = Mathf.Max(1, Mathf.CeilToInt((float)png.Length / PNG_CHUNK_SIZE));
                for (int chunk = 0; chunk < total; chunk++)
                {
                    int start = chunk * PNG_CHUNK_SIZE;
                    int count = Mathf.Min(PNG_CHUNK_SIZE, png.Length - start);
                    var slice = new byte[count];
                    System.Array.Copy(png, start, slice, 0, count);
                    TargetReceiveCanvasPngChunk(conn, id, chunk, total, slice);
                }
            }
        }

        [TargetRpc]
        void TargetReceiveCanvasPngChunk(NetworkConnectionToClient target,
            string canvasId, int chunkIndex, int totalChunks, byte[] chunk)
        {
            if (chunkIndex == 0 || !m_PngAssembly.TryGetValue(canvasId, out var buf))
            {
                buf = new List<byte>();
                m_PngAssembly[canvasId] = buf;
            }
            buf.AddRange(chunk);

            if (chunkIndex + 1 >= totalChunks)
            {
                byte[] png = buf.ToArray();
                m_PngAssembly.Remove(canvasId);

                if (PaintableCanvas.TryResolve(canvasId, out var cv))
                {
                    cv.ImportPngBytes(png);
                }
                else
                {
                    // キャンバス実体が未生成なら一時保管し、Start時に適用する
                    m_PendingPng[canvasId] = png;
                }
            }
        }

        /// <summary>PaintableCanvas.Start から呼ばれ、先着していたPNGがあれば適用する。</summary>
        public void TryApplyPendingSnapshot(PaintableCanvas cv)
        {
            if (cv == null || string.IsNullOrEmpty(cv.UniqueId)) return;
            if (m_PendingPng.TryGetValue(cv.UniqueId, out var png))
            {
                cv.ImportPngBytes(png);
                m_PendingPng.Remove(cv.UniqueId);
            }
        }
    }
}
