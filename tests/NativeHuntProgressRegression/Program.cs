using System.Buffers.Binary;
using System.Text.Json;
using FreshRoot;

int checks = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new Exception(name);
    checks++;
}
CharRow Row(uint quest, int[] counts) => new(1, "synthetic", 0, "test", 100, 0,
    JsonSerializer.Serialize(new { epic_hunt_counts = new Dictionary<uint, int[]> { [quest] = counts },
        accepted_quests = new[] { quest } }));
uint U32(byte[] bytes, int start) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(start, 4));
ushort U16(byte[] bytes, int start) => BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(start, 2));

void Projection(CharRow row, uint id, uint packed, uint total)
{
    Check(CharStore.TryQuestRemainingWire(row, id, out uint actual) && actual == packed, $"{id}: wire");
    Check(CharStore.QuestRemaining(row, id) == total, $"{id}: business total");
    var n561 = Packets.ActiveQuestList(new[] { id }, row);
    Check(n561.Length == 10 && U32(n561, 0) == 1 && U16(n561, 4) == id && U32(n561, 6) == packed,
        $"{id}: N561");
    var c33 = Packets.QuestTriggerProgress(row, (ushort)id);
    Check(c33 != null && c33.Length == 7 && c33[0] == 1 && U16(c33, 1) == id && U32(c33, 3) == packed,
        $"{id}: C33");
}

using var input = typeof(EpicQuests).Assembly.GetManifestResourceStream("FreshRoot.epic-quests-meta.json")!;
using var doc = JsonDocument.Parse(input);
var actualMulti = doc.RootElement.GetProperty("Hunts").EnumerateArray()
    .Where(h => h.GetProperty("Targets").GetArrayLength() > 1)
    .Select(h => h.GetProperty("Quest").GetUInt32()).Append(2942u).Order().ToArray();
uint[] expectedMulti = [3203,3260,3263,3520,3542,3574,3577,3583,3731,3739,3472,674,675,2635,7344,
    13605,13606,13031,13033,13036,13037,13040,13041,13044,13047,13050,13053,13056,6115,8723,17004,2942];
Check(actualMulti.SequenceEqual(expectedMulti.Order()), "exact current 31 metadata + Ekern daily");
foreach (uint id in actualMulti)
{
    var def = EpicQuests.GetHunt(id)!;
    var goals = def.Targets.Select(t => t.Count).ToArray();
    Check(goals.Length is >= 2 and <= 3 && goals.All(x => x is >= 1 and <= 511), $"{id}: native shape");
    uint Expected(int[] done) => (uint)Math.Max(0, goals[0] - done[0])
        + 512u * (uint)Math.Max(0, goals[1] - done[1])
        + (goals.Length == 3 ? 262144u * (uint)Math.Max(0, goals[2] - done[2]) : 0);
    int[][] states = [new int[goals.Length],
        goals.Select((g, i) => i == 0 ? g : g / 2).ToArray(),
        goals, goals.Select(g => g + 1).ToArray()];
    foreach (var done in states)
    {
        CharRow row = Row(id, done);
        string original = row.StateJson;
        uint total = (uint)goals.Zip(done, (a, b) => Math.Max(0, a - b)).Sum();
        Check(EpicQuests.HuntRemaining(row, id) == total, $"{id}: raw total");
        Projection(row, id, Expected(done), total);
        Check(row.StateJson == original, $"{id}: unchanged save");
    }
}
Projection(Row(3443, [5]), 3443, 25, 25);
Projection(Row(3443, [30]), 3443, 0, 0);
Projection(Row(674, [0, 0, 0]), 674, 0x40201, 3);
Projection(Row(3520, [0, 0]), 3520, 0x219, 26);
Projection(Row(2942, [0, 0]), 2942, 0x203, 4);
var nonHunt = Row(65500, []);
Check(!EpicQuests.IsHunt(65500), "nonhunt control");
uint ordinary = CharStore.QuestRemaining(nonHunt, 65500);
Projection(nonHunt, 65500, ordinary, ordinary);
Check(U32(Packets.ActiveQuestList(new uint[] { 674 }), 6) == 1, "no-row fallback");

EpicQuests.HuntTarget T(int count) => new(1, 1, count);
void Reject(EpicQuests.HuntTarget[] targets, int[] counts)
{
    Check(!EpicQuests.TryPackHuntRemaining(new(65500, targets), counts, out uint wire) && wire == 0,
        "unsupported shape or counter");
}
Reject([T(1), T(1), T(1), T(1)], [0, 0, 0, 0]);
Reject([T(512), T(1)], [0, 0]);
Reject([T(0), T(1)], [0, 0]);
Reject([T(1), T(1)], [0]);
Reject([T(1), T(1)], [-1, 0]);
Reject([], []);
Check(EpicQuests.TryPackHuntRemaining(new(65500, [T(511), T(511), T(511)]), [0, 0, 0], out uint max)
    && max == 0x07ffffff, "max valid bits, no bit27");
Console.WriteLine($"原版多目标狩猎线协议回归通过: {checks}");
