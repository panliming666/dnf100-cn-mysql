using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace FreshRoot;

internal sealed record CharacterOrderRequest(bool Swap, bool Before, bool SourceFixed, uint Source,
    bool TargetFixed, uint Target)
{
    // C295 uses two different layouts for swap and insertion, padded to 16 bytes.
    // Some native readers remove trailing zeroes before dispatching the body.
    internal static CharacterOrderRequest? Read(ReadOnlySpan<byte> body)
    {
        if (body.Length is 0 or > 16) return null;
        Span<byte> full = stackalloc byte[16];
        full.Clear(); body.CopyTo(full);
        if (full[0] > 1) return null;
        bool swap = full[0] == 1;
        int offset = swap ? 1 : 2;
        if ((!swap && full[1] > 1) || full[offset] > 1 || full[offset + 5] > 1 ||
            full[(offset + 10)..].IndexOfAnyExcept((byte)0) >= 0) return null;
        return new(swap, !swap && full[1] == 1, full[offset] == 1,
            BinaryPrimitives.ReadUInt32LittleEndian(full[(offset + 1)..]), full[offset + 5] == 1,
            BinaryPrimitives.ReadUInt32LittleEndian(full[(offset + 6)..]));
    }
}

internal enum CharacterOrderResult { Changed, Unchanged, Rejected, PersistenceFailure }
internal sealed record CharacterOrderReplay(ushort Sequence, string Account, CharacterOrderRequest Request, bool Success);

internal static class CharacterOrder
{
    internal const byte FavoriteSlots = 5;

    internal static List<CharRow>? Plan(IReadOnlyList<CharRow> roster, CharacterOrderRequest request)
    {
        var rows = roster.ToList();
        var favorites = rows.Where(r => r.FavoriteSlot != 0).ToDictionary(r => r.Id, r => r.FavoriteSlot);
        int Find(bool favorite, uint slot) => favorite
            ? rows.FindIndex(r => slot != 0 && favorites.GetValueOrDefault(r.Id) == slot)
            : slot < rows.Count ? (int)slot : -1;
        if (request.TargetFixed && request.Target is 0 or > FavoriteSlots) return null;
        int source = Find(request.SourceFixed, request.Source), target = Find(request.TargetFixed, request.Target);
        if (source < 0 || target < 0 && !request.TargetFixed) return null;
        var moved = rows[source];
        if (target < 0)
            favorites[moved.Id] = (byte)request.Target;
        else if (request.Swap || request.TargetFixed)
        {
            var other = rows[target];
            byte sourceFavorite = favorites.GetValueOrDefault(moved.Id), targetFavorite = favorites.GetValueOrDefault(other.Id);
            (rows[source], rows[target]) = (other, moved);
            favorites.Remove(moved.Id); favorites.Remove(other.Id);
            if (targetFavorite != 0) favorites[moved.Id] = targetFavorite;
            if (sourceFavorite != 0 && moved.Id != other.Id) favorites[other.Id] = sourceFavorite;
        }
        else
        {
            if (request.SourceFixed) favorites.Remove(moved.Id);
            if (source != target)
            {
                if (!request.Before) ++target;
                if (source < target) --target;
                rows.RemoveAt(source); rows.Insert(target, moved);
            }
        }
        // Permute existing physical slots; the MySQL writer stages all slot changes in one transaction.
        // No character ID, item, quest, wallet, or StateJson is replaced by a placement operation.
        int[] slots = roster.Select(r => r.Slot).Order().ToArray();
        return rows.Select((row, index) => row with { Slot = slots[index], FavoriteSlot = favorites.GetValueOrDefault(row.Id) }).ToList();
    }
}
