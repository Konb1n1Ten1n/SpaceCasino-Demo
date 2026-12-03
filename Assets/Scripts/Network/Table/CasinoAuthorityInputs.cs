using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace SpaceCasino.Network
{
    /// <summary>画面を持たない卓進行が、同時に届く各席の入力を取りこぼさず回収する。</summary>
    internal sealed class CasinoAuthorityInputs
    {
        readonly CasinoTableSession session;
        public readonly bool[] Players;
        public readonly ulong[] Owners;
        public readonly int[] Chips;

        public CasinoAuthorityInputs(CasinoTableSession session)
        {
            this.session = session;
            Players = new bool[session.SeatCount];
            Owners = new ulong[session.SeatCount];
            Chips = new int[session.SeatCount];
            for (int i = 0; i < Players.Length; i++)
            {
                var seat = session.GetSeat(i);
                Players[i] = seat.Occupant == TableSeatOccupant.LocalOrRemotePlayer;
                Owners[i] = Players[i] ? seat.SteamId : 0;
            }
        }

        public Dictionary<int, UniTask<long[]>> OpenAll(int type, CancellationToken token)
        {
            var pending = new Dictionary<int, UniTask<long[]>>();
            for (int i = 0; i < Players.Length; i++)
                if (Players[i])
                    pending.Add(i, session.ServerAwaitRemoteInputAsync(i, type, token).Preserve());
            return pending;
        }

        public async UniTask ReadChipsAsync(Dictionary<int, UniTask<long[]>> pending, int type)
        {
            foreach (var item in pending)
            {
                var input = await item.Value;
                if (input == null || input.Length != 1 || input[0] < 0 || input[0] > int.MaxValue)
                {
                    // 申告できない本人の画面を先に中断し、残った参加者にはNPCの残高だけを配信する。
                    session.ServerReplaceUnreportedSeat(item.Key, Owners[item.Key]);
                    input = new long[] { 1000 };
                }
                Chips[item.Key] = (int)input[0];
                session.PublishDecision(item.Key, type, input);
            }
        }

        public async UniTask<bool> ReadReplayAsync(int type, CancellationToken token)
        {
            var pending = OpenAll(type, token);
            bool any = false;
            foreach (var item in pending)
            {
                var input = await item.Value;
                bool replay = input != null && input.Length == 1 && input[0] == 1 &&
                    session.GetSeat(item.Key).SteamId == Owners[item.Key];
                session.PublishDecision(item.Key, type, new long[] { replay ? 1 : 0 });
                any |= replay;
                if (!replay) session.ServerHandleClientDisconnect(Owners[item.Key]);
            }
            return any;
        }
    }
}
