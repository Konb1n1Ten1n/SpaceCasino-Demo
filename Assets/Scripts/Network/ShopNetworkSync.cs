using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using Mirror;
using UnityEngine;

namespace SpaceCasino.Network
{
    /// <summary>ショップ1スロット分のネットワーク転送データ。Mirrorが自動でシリアライズする。</summary>
    public struct ShopSlotNetData
    {
        public int SlotIndex;
        public int DataIndex;
        public int MaxStock;
        public int RemainingStock;
    }

    /// <summary>
    /// ホスト権威でショップのラインナップ・在庫をゲストへ同期する。
    /// HomeSceneのネットワークルート（PlanetNetworkSyncと同じ常時アクティブな階層）配下に
    /// NetworkIdentity付きシーンオブジェクトとして配置する。
    /// </summary>
    public class ShopNetworkSync : NetworkBehaviour
    {
        int m_NextRequestId = 1;
        readonly Dictionary<int, UniTaskCompletionSource<bool>> m_PendingRequests = new();

        // ---------------- サーバー（ホスト）側 ----------------

        public override void OnStartServer()
        {
            ShopManager shop = ShopManager.Instance;
            if (shop == null)
            {
                Debug.LogWarning("[ShopNetworkSync] ShopManagerが見つかりません（在庫配信は行われません）");
                return;
            }

            shop.OnSlotStockChanged += ServerOnSlotStockChanged;
            shop.OnShopRefreshed += ServerOnShopRefreshed;
        }

        public override void OnStopServer()
        {
            ShopManager shop = ShopManager.Instance;
            if (shop == null) return;
            shop.OnSlotStockChanged -= ServerOnSlotStockChanged;
            shop.OnShopRefreshed -= ServerOnShopRefreshed;
        }

        [Server]
        void ServerOnSlotStockChanged(int slotIndex)
        {
            ShopSlotState slot = ShopManager.Instance.GetSlot(slotIndex);
            RpcUpdateSlot(slotIndex, slot.RemainingStock, slot.MaxStock);
        }

        [Server]
        void ServerOnShopRefreshed()
        {
            RpcApplyLineup(BuildLineup());
        }

        [Server]
        ShopSlotNetData[] BuildLineup()
        {
            ShopManager shop = ShopManager.Instance;
            int count = shop != null ? shop.SlotCount : 0;
            var arr = new ShopSlotNetData[count];
            for (int i = 0; i < count; i++)
            {
                ShopSlotState slot = shop.GetSlot(i);
                arr[i] = new ShopSlotNetData
                {
                    SlotIndex = i,
                    DataIndex = slot.Data != null ? slot.Data.DataIndex : -1,
                    MaxStock = slot.MaxStock,
                    RemainingStock = slot.RemainingStock,
                };
            }
            return arr;
        }

        /// <summary>参加直後のゲストへ現在のラインナップ全件を送る（ゲストのOnStartClientからpull要求される）。</summary>
        [Server]
        public void ServerSendSnapshot(NetworkConnectionToClient conn)
        {
            TargetApplyLineup(conn, BuildLineup());
        }

        public override void OnStartClient()
        {
            base.OnStartClient();

            // ホスト権威のショップラインナップをゲスト側からpull要求する。
            // OnServerReady内のサーバーpush（TargetRpc）はシーンオブジェクトのspawn直後という
            // タイミングで受信側に届かないことがあるため（Mirror既知の挙動）、spawn完了が保証される
            // この時点で明示的に要求する（PlanetNetworkSyncと同型）。
            if (!isServer)
                CmdRequestSnapshot();
        }

        [Command(requiresAuthority = false)]
        void CmdRequestSnapshot(NetworkConnectionToClient sender = null)
        {
            ServerSendSnapshot(sender);
        }

        /// <summary>ゲストの購入要求。ホストが在庫を検証・減算し、成否を要求元へ返す。</summary>
        [Command(requiresAuthority = false)]
        public void CmdRequestPurchase(int slotIndex, int quantity, int requestId, NetworkConnectionToClient sender = null)
        {
            bool ok = ShopManager.Instance != null && ShopManager.Instance.TryPurchase(slotIndex, quantity);
            // TryPurchase成功時は OnSlotStockChanged → RpcUpdateSlot で全員へ在庫が配信される。
            TargetPurchaseResult(sender, requestId, ok);
        }

        // ---------------- クライアント（ゲスト）側 ----------------

        /// <summary>ゲストのショップ購入要求。ホストの検証結果（成否）を待って返す。</summary>
        public async UniTask<bool> RequestPurchaseAsync(int slotIndex, int quantity)
        {
            int requestId = m_NextRequestId++;
            var tcs = new UniTaskCompletionSource<bool>();
            m_PendingRequests[requestId] = tcs;

            CmdRequestPurchase(slotIndex, quantity, requestId);

            try
            {
                // 応答が無い場合の保険（5秒で失敗扱い）
                return await tcs.Task.Timeout(TimeSpan.FromSeconds(5));
            }
            catch (TimeoutException)
            {
                return false;
            }
            finally
            {
                m_PendingRequests.Remove(requestId);
            }
        }

        [TargetRpc]
        void TargetPurchaseResult(NetworkConnectionToClient target, int requestId, bool success)
        {
            if (m_PendingRequests.TryGetValue(requestId, out UniTaskCompletionSource<bool> tcs))
                tcs.TrySetResult(success);
        }

        [ClientRpc]
        void RpcUpdateSlot(int slotIndex, int remainingStock, int maxStock)
        {
            if (isServer) return; // ホスト自身は既にローカルで減算済み
            ShopManager.Instance?.ApplyNetworkSlotStock(slotIndex, remainingStock, maxStock);
        }

        [ClientRpc]
        void RpcApplyLineup(ShopSlotNetData[] slots)
        {
            if (isServer) return;
            ApplyLineupAsync(slots).Forget();
        }

        [TargetRpc]
        void TargetApplyLineup(NetworkConnectionToClient target, ShopSlotNetData[] slots)
        {
            if (isServer) return;
            ApplyLineupAsync(slots).Forget();
        }

        async UniTaskVoid ApplyLineupAsync(ShopSlotNetData[] slots)
        {
            // 自分のセーブロード完了を待ってから上書きする（PlanetNetworkSyncと同型のクロバー対策）。
            await UniTask.WaitUntil(
                () => SaveManager.Instance != null &&
                      SaveManager.Instance.IsLoadCompleted &&
                      ShopManager.Instance != null,
                cancellationToken: this.GetCancellationTokenOnDestroy());

            var list = new List<ShopSlotSaveState>(slots.Length);
            foreach (ShopSlotNetData s in slots)
            {
                list.Add(new ShopSlotSaveState
                {
                    DataIndex = s.DataIndex,
                    MaxStock = s.MaxStock,
                    RemainingStock = s.RemainingStock,
                });
            }

            ShopManager.Instance.ApplyNetworkSnapshot(list);
            Debug.Log($"[ShopNetworkSync] ホストのショップラインナップ適用: {list.Count}スロット");
        }
    }
}
