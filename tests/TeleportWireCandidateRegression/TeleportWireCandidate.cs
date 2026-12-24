using System.Buffers.Binary;

// Offline-only Gitee reference contract. This is not a registered game handler,
// a current-client protocol claim, or authorization to move/debit a character.
internal readonly record struct TeleportWireCandidate(
    ushort Slot, uint Item, byte List, uint Town, byte Area,
    ushort X, ushort Y, byte? Mode)
{
    internal const ushort DefaultCoordinate = 32767;
    internal bool DefaultPoint => X == DefaultCoordinate && Y == DefaultCoordinate;

    internal static bool TryParse(ReadOnlySpan<byte> input, out TeleportWireCandidate result)
    {
        result = default;
        if (input.Length != 16 && input.Length != 17) return false;
        var value = new TeleportWireCandidate(
            BinaryPrimitives.ReadUInt16LittleEndian(input),
            BinaryPrimitives.ReadUInt32LittleEndian(input[2..]),
            input[6],
            BinaryPrimitives.ReadUInt32LittleEndian(input[7..]),
            input[11],
            BinaryPrimitives.ReadUInt16LittleEndian(input[12..]),
            BinaryPrimitives.ReadUInt16LittleEndian(input[14..]),
            input.Length == 17 ? input[16] : null);
        if (value.List != 0 || value.Item == 0 || value.Town > byte.MaxValue ||
            (value.Mode.HasValue && value.Mode.Value != 1) ||
            value.X > DefaultCoordinate || value.Y > DefaultCoordinate ||
            ((value.X == DefaultCoordinate) != (value.Y == DefaultCoordinate)))
            return false;
        result = value;
        return true;
    }

    // This intersection uses only the previously identified older PVF's
    // generic travel type, level 60 and listed town IDs. It is a diagnostic
    // exclusion filter, never sufficient proof of current-version eligibility.
    internal bool MatchesOlderGenericItemReference(int level, uint sourceTown, uint sourceArea)
        => Item == 2600014 && level >= 60 &&
           (Town != sourceTown || Area != sourceArea) &&
           Town is 1 or 2 or 3 or 4 or 5 or 6 or 9 or 11 or 14 or 17 or 18 or 20 or 21 or 22 or 30 or 31;
}
