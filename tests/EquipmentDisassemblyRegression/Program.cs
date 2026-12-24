// Focused preflight contract using only synthetic snapshots, no live player database.
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

const long ordinary = 101011020;
const long pcRental = 401000097;
const long privilegeRental = 401040084;
var validate = typeof(CharStore).GetMethod("ValidateDisassemblyTargets",
    BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("分解前置检查未找到");

int checks = 0;
void Check(bool pass, string name)
{
    if (!pass) throw new InvalidOperationException("FAIL " + name);
    checks++;
    Console.WriteLine("PASS " + name);
}

// The fixture goes through the actual production inventory parser and exactly
// the same preflight used by NPC, shortcuts and expert-job transactions.
CharRow Synthetic(long[] items, Dictionary<int, CharStore.CraftState>? craft = null, int? locked = null)
{
    var root = new JsonObject
    {
        ["inventory"] = JsonSerializer.SerializeToNode(items.Select((item, index) => new long[] { index + 9, item, 1 }))
    };
    if (craft != null) root["equipment_craft"] = JsonSerializer.SerializeToNode(craft);
    if (locked.HasValue) root["inventory_locks"] = new JsonObject { [locked.Value.ToString()] = true };
    return new CharRow(1, "synthetic-audit", 0, "分解回归", 100, 0, root.ToJsonString());
}

(bool Accepted, string Reason) Validate(CharRow row, params ushort[] slots)
{
    var inventory = CharStore.GetInventory(row);
    var root = JsonNode.Parse(row.StateJson)!.AsObject();
    string snapshot = root.ToJsonString();
    var original = inventory.ToArray();
    object?[] arguments = [row, slots, inventory, root, null];
    var accepted = (bool)validate.Invoke(null, arguments)!;
    if (!inventory.SequenceEqual(original) || root.ToJsonString() != snapshot)
        throw new InvalidOperationException("分解前置检查修改了背包或存档");
    return (accepted, (string)arguments[4]!);
}

Check(EquipmentMetadata.Rarity(ordinary) >= 0 &&
      EquipmentMetadata.Rarity(pcRental) >= 0 &&
      EquipmentMetadata.Rarity(privilegeRental) >= 0,
      "three fixtures are known equipment from the current catalog");
Check(Validate(Synthetic([ordinary]), 9).Accepted, "ordinary equipment still eligible");
var legacyPc = Validate(Synthetic([pcRental]), 9);
Check(!legacyPc.Accepted && legacyPc.Reason.Contains("租赁"), "old PC rental without craft marker rejected");
var legacyPrivilege = Validate(Synthetic([privilegeRental]), 9);
Check(!legacyPrivilege.Accepted && legacyPrivilege.Reason.Contains("租赁"), "old privilege rental without craft marker rejected");
var reusedSlot = Validate(Synthetic([pcRental], new() { [9] = new(ordinary) }), 9);
Check(!reusedSlot.Accepted && reusedSlot.Reason.Contains("租赁"), "stale craft marker cannot authorize a rental");
Check(!Validate(Synthetic([pcRental], new() { [9] = new(pcRental, NoDisassembly: true) }), 9).Accepted,
      "existing marked rental remains rejected");
Check(!Validate(Synthetic([ordinary], new() { [9] = new(ordinary, NoDisassembly: true) }), 9).Accepted,
      "existing per-instance prohibition retained");
Check(!Validate(Synthetic([ordinary], locked: 9), 9).Accepted,
      "locked ordinary equipment remains rejected");
var mixed = Synthetic([ordinary, pcRental]);
Check(!Validate(mixed, 9, 10).Accepted && !Validate(mixed, 10, 9).Accepted,
      "entire mixed batch rejected in either selection order");
Check(Validate(mixed, 9).Accepted, "unselected rental does not block ordinary target");
Check(!Validate(Synthetic([ordinary]), 10).Accepted, "missing slot remains rejected");

// The actual production recovery method (C235 and C26 with a tool) uses
// the embedded PVF exports. These are not invented prices or client captures.
var expert = typeof(CharStore).Assembly.GetType("FreshRoot.ExpertJobs", throwOnError: true)!;
var recover = expert.GetMethod("Recover", BindingFlags.Static | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("副职业回收规则未找到");
var basis = expert.GetMethod("RecoveryValue", BindingFlags.Static | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("副职业回收价基数未找到");
(int original, int sale, int rarity) Metadata(long item) =>
    (EquipmentMetadata.Price(item), EquipmentMetadata.SellPrice(item), EquipmentMetadata.Rarity(item));
(uint Product, uint Count, int Exp) Recover(long item, long tool, int machine)
    => ((uint, uint, int))recover.Invoke(null, [item, tool, machine])!;
int Basis(int sale, int original) => (int)basis.Invoke(null, [sale, original])!;
bool ValidReward((uint Product, uint Count, int Exp) reward, uint product, uint count)
    => reward.Product == product && reward.Count == count && reward.Exp is >= 0 and <= 1;

Check(Metadata(100050921) == (106000, 16960, 4), "actual epic sale value and original price differ");
Check(ValidReward(Recover(100050921, 0, 1), 3037, 152), "rank-one machine uses epic sale value, not 954");
Check(Enumerable.Range(7, 5).All(rank => ValidReward(Recover(100050921, 0, rank), 3037, 203)),
      "rank-seven through eleven retain existing rate with sale value");
Check(Metadata(101040585) == (189000, 30240, 6), "actual legendary material fixture has separate sale value");
Check(ValidReward(Recover(101040585, 0, 1), 3037, 217), "rank-one machine retains rarity-six coefficient");
Check(ValidReward(Recover(101040585, 2600482, 0), 3227, 8), "native extraction keeps product and coefficient");
Check(Metadata(27601) == (-1, 302, 0) && ValidReward(Recover(27601, 0, 1), 3037, 1),
      "known sale value survives absent original price");
Check(Basis(0, 106000) == 0, "known zero sale value is not an unknown price");
Check(Basis(-1, 106000) == 106000 && Basis(-1, -1) == 0,
      "missing sale value retains legacy estimate and zero fallback");
Check(Recover(100050921, 0, 0) == default && Recover(100050921, 0, 12) == default &&
      Recover(100050921, 2600482, 0) == default && Recover(101040585, uint.MaxValue, 0) == default,
      "invalid machine or unsupported extraction remains unavailable");

// Ordinary NPC C26 uses a separate user-specified random quantity rule. It
// must not pick up the new expert-job sale value estimate.
var ordinaryRewards = typeof(GameServer).GetMethod("DisassemblyRewards", BindingFlags.Static | BindingFlags.NonPublic)
    ?? throw new InvalidOperationException("NPC 分解奖励规则未找到");
bool OrdinaryNpcUsesOriginalRule(int seed)
{
    object?[] arguments = [100050921u, new Random(seed), false];
    var rewards = (List<(uint ItemId, uint Qty)>)ordinaryRewards.Invoke(null, arguments)!;
    return (bool)arguments[2]! && rewards.Count(r => r.ItemId == 3037 && r.Qty is >= 5 and <= 10) == 1 &&
        rewards.Count(r => r.ItemId == 10158124 && r.Qty == 1) == 1;
}
Check(Enumerable.Range(0, 32).All(OrdinaryNpcUsesOriginalRule),
      "ordinary NPC random quantities and epic soul unchanged");

Console.WriteLine($"Equipment disassembly preflight and recovery: {checks} assertions passed.");
