#nullable enable
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    // This operation is intentionally separate from gm-panel: remote GM's
    // existing generic panel allow-list must not gain the new read.
    internal async Task<object> GmAuctionOwnAsync(JsonElement payload)
    {
        var query = GmAuctionOwnRead.Parse(payload);
        await _auctionLock.WaitAsync();
        try
        {
            // No EnsureAuctionStateAsync: its cold-load recovery can write.
            GmAuctionOwnRead.Snapshot ReadSnapshot()
            {
                // Read the durable document without touching the writer's CAS
                // revision cache. A failed final write may have left Pending
                // on disk even though the in-memory field was cleared.
                var durable = GmAuctionOwnRead.ReadDocument(_store.PeekNativeDocument("auction-mailbox"),
                    () => File.Exists(AuctionFilePath()));
                if (_auctionState is not { } state)
                    return durable;
                if (state.Pending != null || state.Listings == null || state.Bids == null ||
                    state.History == null || state.Mails == null || state.NextId == 0)
                    throw new InvalidDataException("拍卖快照无法确认，请稍后刷新。");
                var live = new GmAuctionOwnRead.Snapshot(state.Listings.Select(l =>
                    new GmAuctionOwnRead.Offer(l.Id, l.SellerCharId, l.SellerAccount, l.ItemId, l.Count,
                        l.UnitPrice, l.TotalPrice, l.ListedAt, l.ExpiresAt, l.IsBot, l.IsConsignment)).ToArray(), state.NextId);
                return GmAuctionOwnRead.VerifySnapshot(durable, live);
            }

            // Only the selected real character and its account, checked again
            // after the snapshot. No account-wide role or public seller query.
            return GmAuctionOwnRead.Read(query, id => _store.FindCharacter(id)?.AccountId,
                ReadSnapshot, AuctionServicesEnabled, AuctionNow());
        }
        finally { _auctionLock.Release(); }
    }
}
