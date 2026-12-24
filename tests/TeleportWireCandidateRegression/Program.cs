using System.Reflection;
using System.Text;
using System.Buffers.Binary;
using FreshRoot;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
int checkedCount = 0, failures = 0;
void Check(bool valid, string label) {
    checkedCount++;
    if (!valid) failures++;
    Console.WriteLine((valid ? "PASS " : "FAIL ") + label);
}
byte[] Make(uint item = 2600014, uint town = 6, byte area = 0, ushort x = 886,
    ushort y = 204, byte? mode = null, byte list = 0)
{
    byte[] body = new byte[mode.HasValue ? 17 : 16];
    BinaryPrimitives.WriteUInt16LittleEndian(body, 3);
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(2), item);
    body[6] = list;
    BinaryPrimitives.WriteUInt32LittleEndian(body.AsSpan(7), town);
    body[11] = area;
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(12), x);
    BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(14), y);
    if (mode.HasValue) body[16] = mode.Value;
    return body;
}

Check(TeleportWireCandidate.TryParse(Make(), out var point) &&
    point is { Slot: 3, Item: 2600014, List: 0, Town: 6, Area: 0, X: 886, Y: 204, Mode: null, DefaultPoint: false },
    "16B Gitee reference shape");
Check(TeleportWireCandidate.TryParse(Make(mode: 1), out var extended) &&
    extended.Mode == 1 && extended.X == point.X && extended.Y == point.Y,
    "17B native mode");
Check(TeleportWireCandidate.TryParse(Make(x: 32767, y: 32767), out var warp) && warp.DefaultPoint,
    "paired sentinel recognized, not resolved");
Check(!TeleportWireCandidate.TryParse(Make(x: 32767), out _), "single X sentinel refused");
Check(!TeleportWireCandidate.TryParse(Make(y: 32767), out _), "single Y sentinel refused");
Check(!TeleportWireCandidate.TryParse(Make(x: 32768), out _), "out-of-range X");
Check(!TeleportWireCandidate.TryParse(Make(y: 65535), out _), "out-of-range Y");
Check(!TeleportWireCandidate.TryParse(Make(town: 256), out _), "town overflow");
Check(!TeleportWireCandidate.TryParse(Make(town: uint.MaxValue), out _), "town overflow max");
Check(!TeleportWireCandidate.TryParse(Make(list: 1), out _), "other list refused");
Check(!TeleportWireCandidate.TryParse(Make(item: 0), out _), "zero template refused");
foreach (byte mode in new byte[] { 0, 2, 255 })
    Check(!TeleportWireCandidate.TryParse(Make(mode: mode), out _), $"unsupported mode {mode}");
foreach (int length in new[] { 0, 11, 13, 15, 18, 20 })
    Check(!TeleportWireCandidate.TryParse(new byte[length], out _), $"unsupported length {length}");

Check(point.MatchesOlderGenericItemReference(60, 39, 0), "older generic potion reference level 60");
Check(!point.MatchesOlderGenericItemReference(59, 39, 0), "older generic potion below 60");
Check(!point.MatchesOlderGenericItemReference(100, 6, 0), "same area not candidate");
foreach (uint id in new uint[] {490701707, 2749064, 2680443, 2680728, 2680784, 8}) {
    Check(TeleportWireCandidate.TryParse(Make(item: id), out var other) &&
        !other.MatchesOlderGenericItemReference(100, 39, 0),
        $"template {id} never generic travel candidate");
}
Check(TeleportWireCandidate.TryParse(Make(town: 92), out var newTown) &&
    !newTown.MatchesOlderGenericItemReference(100, 39, 0),
    "no inferred migration to unlisted new town");

// Actual current production town policy, evaluated read-only with synthetic rows.
// This still is not proof that an older item can use the point.
var type = typeof(CharStore).Assembly.GetType("FreshRoot.TownResume")!;
var allowed = type.GetMethod("Allowed", BindingFlags.NonPublic | BindingFlags.Instance)!;
bool CurrentPointAllowed(int level, bool quest, int x, int y) {
    var row = new CharRow(1, "synthetic", 0, "synthetic", level, 0,
        quest ? "{\"completed_quests\":[3515]}" : "{\"completed_quests\":[]}");
    string before = row.StateJson;
    var location = Activator.CreateInstance(type, [6u, 0u, x, y, (byte)5])!;
    bool value = allowed.Invoke(location, [row]) is true;
    if (before != row.StateJson) throw new InvalidOperationException("Read-only policy mutated source state");
    return value;
}
Check(CurrentPointAllowed(63, true, 886, 204), "current Gent region gate+walkable point");
Check(!CurrentPointAllowed(62, true, 886, 204), "current Gent level gate");
Check(!CurrentPointAllowed(63, false, 886, 204), "current Gent quest gate");
Check(!CurrentPointAllowed(63, true, 32000, 32000), "current Gent non-walkable destination");
Console.WriteLine($"{checkedCount-failures}/{checkedCount} offline assertions; {failures} failures. No handler, inventory debit, database, client, or travel execution.");
return failures == 0 ? 0 : 1;
