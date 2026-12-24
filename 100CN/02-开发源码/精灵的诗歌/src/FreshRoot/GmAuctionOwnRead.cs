#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FreshRoot;

// Only scalar listings leave the read boundary; no seller account, bids,
// item bytes, transfer details, mailbox, or history in the returned DTO.
internal static class GmAuctionOwnRead
{
    internal sealed record Query(int CharacterId, string AccountId, uint? ItemId, int Page, int PageSize);
    internal sealed record Offer(ulong Id, int SellerCharId, string SellerAccount, long ItemId,
        long Count, uint UnitPrice, uint TotalPrice, long ListedAt, long ExpiresAt,
        bool IsBot, bool IsConsignment);
    internal sealed record Snapshot(Offer[] Offers, ulong NextId = 1);
    internal sealed record Row(string ListingId, uint ItemId, string Count, uint UnitPrice, uint TotalPrice,
        long ListedAt, long ExpiresAt);
    internal sealed record PageResult(bool MarketEnabled, int Page, int PageSize, int Total, Row[] Rows);

    internal static Query Parse(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object) throw BadQuery();
        var fields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in body.EnumerateObject())
            if (!fields.Add(field.Name) || field.Name is not ("characterId" or "accountId" or "itemId" or "page" or "pageSize"))
                throw BadQuery();
        if (!body.TryGetProperty("characterId", out var role) || role.ValueKind != JsonValueKind.Number ||
            !role.TryGetInt32(out int characterId) || characterId <= 0 ||
            !body.TryGetProperty("accountId", out var account) || account.ValueKind != JsonValueKind.String ||
            account.GetString() is not { Length: > 0 and <= 128 } accountId ||
            string.IsNullOrWhiteSpace(accountId)) throw BadQuery();
        uint? item = null;
        if (body.TryGetProperty("itemId", out var filter) && filter.ValueKind != JsonValueKind.Null)
        {
            if (filter.ValueKind != JsonValueKind.Number || !filter.TryGetUInt32(out uint id) || id == 0)
                throw BadQuery();
            item = id;
        }
        int page = Positive(body, "page", 1, int.MaxValue);
        int size = Positive(body, "pageSize", 20, 100);
        return new(characterId, accountId, item, page, size);
    }

    private static InvalidDataException BadQuery() => new("拍卖查询参数无效。");
    private static InvalidDataException Untrusted() => new("拍卖快照无法确认，请稍后刷新。");
    private static int Positive(JsonElement body, string field, int fallback, int max)
    {
        if (!body.TryGetProperty(field, out var v)) return fallback;
        if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int x) || x < 1 || x > max)
            throw BadQuery();
        return x;
    }

    // Old/partly written data must not look like an empty shop. Do not load,
    // recover, normalize, or install this document in the live market state.
    internal static Snapshot ReadDocument(byte[]? saved, Func<bool> legacyExists)
    {
        if (saved == null)
        {
            if (legacyExists()) throw new InvalidDataException("检测到旧拍卖记录，请先完成明确的 MySQL 导入。");
            // A missing document does not establish an empty, current market.
            throw Untrusted();
        }
        try
        {
            using var doc = JsonDocument.Parse(saved);
            var root = doc.RootElement;
            UniqueObject(root);
            if (root.TryGetProperty("Pending", out var pending) && pending.ValueKind != JsonValueKind.Null)
                throw Untrusted();
            ulong nextId = root.GetProperty("NextId").GetUInt64();
            if (nextId == 0) throw Untrusted();
            foreach (string name in new[] { "Listings", "Bids", "History", "Mails" })
                if (root.GetProperty(name).ValueKind != JsonValueKind.Array) throw Untrusted();

            var offers = root.GetProperty("Listings").EnumerateArray().Select(l =>
            {
                UniqueObject(l);
                return new Offer(l.GetProperty("Id").GetUInt64(), l.GetProperty("SellerCharId").GetInt32(),
                    l.GetProperty("SellerAccount").GetString() ?? throw Untrusted(),
                    l.GetProperty("ItemId").GetInt64(), l.GetProperty("Count").GetInt64(),
                    l.GetProperty("UnitPrice").GetUInt32(), l.GetProperty("TotalPrice").GetUInt32(),
                    l.GetProperty("ListedAt").GetInt64(), l.GetProperty("ExpiresAt").GetInt64(),
                    l.GetProperty("IsBot").GetBoolean(), l.GetProperty("IsConsignment").GetBoolean());
            }).ToArray();
            return new(offers, nextId);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            throw Untrusted();
        }
    }

    private static void UniqueObject(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.Object) throw Untrusted();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in value.EnumerateObject())
            if (!names.Add(field.Name)) throw Untrusted();
    }

    // A failed final market write may leave the persistent document pending
    // even when the live Pending field has already been cleared. The durable
    // snapshot must be verified before an existing in-memory view is trusted.
    internal static Snapshot VerifySnapshot(Snapshot durable, Snapshot? live)
    {
        if (live != null && (durable.NextId != live.NextId ||
            !durable.Offers.SequenceEqual(live.Offers))) throw Untrusted();
        return durable;
    }

    // Both owner checks run while the caller holds the market lock; a stale
    // account/character selection never receives a different character's data.
    internal static PageResult Read(Query q, Func<int, string?> currentAccount,
        Func<Snapshot> snapshot, bool marketEnabled, long now)
    {
        if (q.CharacterId <= 0 || string.IsNullOrWhiteSpace(q.AccountId) || q.AccountId.Length > 128 ||
            q.ItemId == 0 || q.Page < 1 || q.PageSize is < 1 or > 100) throw BadQuery();
        bool Owns() => string.Equals(currentAccount(q.CharacterId), q.AccountId, StringComparison.Ordinal);
        if (!Owns()) throw new InvalidDataException("选中角色或账号已变化，请刷新。");
        var current = snapshot();
        if (current.NextId == 0 || current.Offers.Any(l => l.Id == 0) ||
            current.Offers.Select(l => l.Id).Distinct().Count() != current.Offers.Length)
            throw Untrusted();

        var eligible = current.Offers.Where(l => l.SellerCharId == q.CharacterId &&
            string.Equals(l.SellerAccount, q.AccountId, StringComparison.Ordinal) &&
            !l.IsBot && !l.IsConsignment && l.ExpiresAt > now).ToArray();
        if (eligible.Any(l => l.ItemId is <= 0 or > uint.MaxValue || l.Count <= 0 ||
            l.ListedAt < 0 || l.ExpiresAt <= l.ListedAt)) throw Untrusted();
        var ordered = eligible.Where(l => !q.ItemId.HasValue || l.ItemId == q.ItemId.Value)
            .OrderByDescending(l => l.ListedAt).ThenByDescending(l => l.Id).ToArray();
        long offset = checked(((long)q.Page - 1) * q.PageSize);
        if (!Owns()) throw new InvalidDataException("选中角色或账号已变化，请刷新。");
        // A disabled market has no currently tradable listings. Do not turn
        // it on or trigger expiration just to serve a read.
        if (!marketEnabled) return new(false, q.Page, q.PageSize, 0, Array.Empty<Row>());
        var rows = offset >= ordered.Length ? Array.Empty<Row>() : ordered.Skip((int)offset)
            .Take(q.PageSize).Select(l => new Row(l.Id.ToString(CultureInfo.InvariantCulture),
                (uint)l.ItemId, l.Count.ToString(CultureInfo.InvariantCulture), l.UnitPrice, l.TotalPrice,
                l.ListedAt, l.ExpiresAt)).ToArray();
        return new(true, q.Page, q.PageSize, ordered.Length, rows);
    }
}
