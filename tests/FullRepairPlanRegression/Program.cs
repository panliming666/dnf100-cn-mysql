using System.Reflection;
using System.Text.Json.Nodes;
using FreshRoot;

const uint low = 27601;
const uint high = 101040585;
const uint title = 400330062;
const int wornWeapon = 65536 + 11;
int checks = 0;
void Check(bool pass, string name)
{
    if (!pass) throw new InvalidOperationException("FAIL " + name);
    checks++;
    Console.WriteLine("PASS " + name);
}

var planMethod = typeof(CharStore).GetMethod("PlanGiteeFullRepair", BindingFlags.NonPublic | BindingFlags.Static)
    ?? throw new InvalidOperationException("全修候选规划未找到");
object? Plan(CharRow row) => planMethod.Invoke(null, [row]);
long Total(object plan) => (long)plan.GetType().GetProperty("Total")!.GetValue(plan)!;
string State(object plan) => (string)plan.GetType().GetProperty("ProposedState")!.GetValue(plan)!;
object[] Targets(object plan) => ((System.Collections.IEnumerable)plan.GetType().GetProperty("Targets")!
    .GetValue(plan)!).Cast<object>().ToArray();
int Key(object item) => (int)item.GetType().GetProperty("Key")!.GetValue(item)!;

CharRow Fixture(int gold = 200000, int stage = 0)
{
    var root = new JsonObject
    {
        ["gold"] = gold,
        ["inventory_expansion_stage"] = stage,
        ["inventory"] = new JsonArray(new JsonArray(8, low, 1), new JsonArray(9, low, 1),
            new JsonArray(10, title, 1), new JsonArray(40, high, 1)),
        ["equipment"] = new JsonArray(new JsonArray(11, high)),
        ["durability"] = new JsonObject { ["8"]=0, ["9"]=10, [wornWeapon.ToString()]=10 },
        ["inventory_locks"] = new JsonObject { ["9"]=true, [wornWeapon.ToString()]=true },
        ["equipment_craft"] = new JsonObject { ["9"]=new JsonObject { ["Item"]=low, ["Upgrade"]=8 } },
        ["unrelated"] = new JsonArray("保留", 123)
    };
    return new CharRow(1, "synthetic-full-repair", 0, "测试", 100, 0, root.ToJsonString());
}
CharRow Edit(CharRow row, Action<JsonObject> update)
{
    var root = JsonNode.Parse(row.StateJson)!.AsObject();
    update(root);
    return row with {StateJson=root.ToJsonString()};
}
CharRow Single(int slot, int stage=0) => Edit(Fixture(stage:stage), root =>
{
    root["inventory"] = new JsonArray(new JsonArray(slot, low, 1));
    root["equipment"] = new JsonArray();
    root["durability"] = new JsonObject { [slot.ToString()]=10 };
    root.Remove("equipment_craft");
});

Check(RepairCatalog.Rule((int)low) == (1680,3,45) && RepairCatalog.Rule((int)high) == (151200,105,48),
      "real embedded equipment definitions");
Check(RepairCatalog.Cost((int)low,0,0,false)==113 && RepairCatalog.Cost((int)low,10,8,false)==88 &&
      RepairCatalog.Cost((int)high,10,0,false)==110800, "existing ordinary price vectors unchanged");

var before = Fixture();
string original = before.StateJson;
var planned = Plan(before) ?? throw new InvalidOperationException("合法全修规划失败");
Check(Targets(planned).Select(Key).SequenceEqual(new[]{8,9,wornWeapon}), "quickbar, ordinary bag and worn canonical targets");
Check(Total(planned)==111001 && CharStore.GetGold(before)==200000 && before.StateJson==original,
      "exact per-instance aggregate without changing original state");
var after = before with { StateJson=State(planned) };
Check(CharStore.GetGold(after)==88999 &&
      CharStore.GetDurabilityFor(after,(int)low,8)==45 && CharStore.GetDurabilityFor(after,(int)low,9)==45 &&
      CharStore.GetDurabilityFor(after,(int)high,wornWeapon)==48, "all valid targets and gold are in one proposed state");
Check(CharStore.GetInventory(after).SequenceEqual(CharStore.GetInventory(before)) &&
      CharStore.GetEquipment(after).SequenceEqual(CharStore.GetEquipment(before)),
      "independent equal-template items and positions retained");
var oldRoot = JsonNode.Parse(original)!.AsObject();
var newRoot = JsonNode.Parse(after.StateJson)!.AsObject();
foreach(var key in new[]{"gold","durability"}) {oldRoot.Remove(key);newRoot.Remove(key);}
Check(JsonNode.DeepEquals(oldRoot,newRoot), "locks, craft records and unrelated state unchanged");
Check(CharStore.GetDurabilityFor(after,(int)high,40)==48 &&
      !CharStore.GetDurability(after).ContainsKey(40) && !CharStore.GetDurability(after).ContainsKey(10),
      "already full equipment and no-rule title skipped");

var noOp=Plan(after)!;
Check(Total(noOp)==0 && Targets(noOp).Length==0 && State(noOp)==after.StateJson, "full repair replay is zero-cost exact no-op");
Check(Plan(Fixture(gold:111000))==null, "insufficient balance rejects entire proposal");
var exact=Plan(Fixture(gold:111001))!;
Check(CharStore.GetGold(before with { StateJson=State(exact) })==0, "exact balance accepted");

Check(Plan(Single(40))!=null && Plan(Single(41))==null, "base unlocked bag boundary");
Check(Plan(Single(48,1))!=null && Plan(Single(49,1))==null, "first native eight-slot expansion boundary");
Check(Plan(Single(64,3))!=null && Plan(Single(65,3))==null, "full native expansion boundary and material tab rejected");
Check(Plan(Single(3))!=null && Plan(Single(2))==null, "six-slot quickbar and reserved slot");
Check(Plan(Edit(before,r=>r["inventory"]!.AsArray().Add(new JsonArray(9,low,1))))==null,
      "duplicate ordinary equipment slot rejected");
Check(Plan(Edit(before,r=>r["equipment"]!.AsArray().Add(new JsonArray(11,high))))==null,
      "duplicate worn equipment key rejected");
Check(Plan(Edit(before,r=>r["inventory"]!.AsArray()[1]!.AsArray()[2]=2))==null,
      "ordinary equipment must be an independent instance");
Check(Plan(Edit(before,r=>r["equipment"]!.AsArray()[0]!.AsArray()[0]=14))==null,
      "weapon cannot be repaired under an unrelated worn slot key");
Check(Plan(Edit(before,r=>r["durability"]!.AsObject()["9"]=-1))==null &&
      Plan(Edit(before,r=>r["durability"]!.AsObject()["9"]=46))==null,
      "negative or over-maximum persisted durability rejected as a whole");
Check(Plan(Edit(before,r=>r["durability"]="invalid"))==null, "invalid durability map rejected");
Check(Plan(Edit(before,r=>r["gold"]=-1))==null, "invalid gold snapshot rejected");

Console.WriteLine($"Gitee full repair candidate: {checks} assertions passed (planning only).");
