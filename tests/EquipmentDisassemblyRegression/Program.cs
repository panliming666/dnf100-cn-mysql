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

Console.WriteLine($"Equipment disassembly preflight: {checks} assertions passed.");
