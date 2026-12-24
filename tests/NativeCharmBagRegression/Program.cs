using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
long[] ids=[400360007,400360011,400360012,400360018,400360019,400360020,400360021,400360022,400360023,400360024,400360025,400360026,400360027];
const long charm=400360007, ordinary=100060745;
using(var resource=typeof(GiftCatalog).Assembly.GetManifestResourceStream("FreshRoot.equipment-kinds.json.gz")!)
using(var gzip=new GZipStream(resource,CompressionMode.Decompress))
{
    var table=JsonSerializer.Deserialize<Dictionary<long,string>>(gzip)!;
    Check(table.Where(p=>p.Value=="[charm]").Select(p=>p.Key).OrderBy(i=>i).SequenceEqual(ids),
        "frozen client catalog has exactly the thirteen specified charm IDs");
    Check(ids.All(GiftCatalog.IsNativeCharm) && !GiftCatalog.IsNativeCharm(400360008) &&
        !GiftCatalog.IsNativeCharm(400360028) && !GiftCatalog.IsNativeCharm(ordinary),
        "only the exact native charm classification is enabled, not a numeric range");
}
CharRow Row(string json)=>new(1,"charm_regression",0,"测试",100,0,json);
var empty=Row("{}");
Check(ids.All(id=>CharStore.CategoryRange(id)==(9,64) && CharStore.BagRange(empty,id)==(9,40) &&
    CharStore.SeparateCopies(id)),
    "all original charms use equipment bag and independent item copies");
Check(ids.All(id=>CharStore.WornSlotForEquipment(id)==-1 && !CharStore.IsKnownEquipment(id)),
    "bag classification does not invent a worn equipment slot or other equipment eligibility");
Check(ids.All(id=>RepairCatalog.Rule((int)id) is {Maximum:100}),
    "original repair metadata retained unchanged");
Check(CharStore.AllowedBagPosition(empty,charm,3) && CharStore.AllowedBagPosition(empty,charm,8) &&
    CharStore.AllowedBagPosition(empty,charm,9) && CharStore.AllowedBagPosition(empty,charm,40) &&
    !CharStore.AllowedBagPosition(empty,charm,2) && !CharStore.AllowedBagPosition(empty,charm,41) &&
    !CharStore.AllowedBagPosition(empty,charm,65),
    "quickbar, base equipment slots and wrong-slot boundaries");
var expanded=Row("""{"inventory_expansion_stage":1}""");
var maxExpanded=Row("""{"inventory_expansion_stage":3}""");
Check(CharStore.BagRange(expanded,charm)==(9,48) && CharStore.AllowedBagPosition(expanded,charm,48) &&
    !CharStore.AllowedBagPosition(expanded,charm,49) &&
    CharStore.BagRange(maxExpanded,charm)==(9,64) && CharStore.AllowedBagPosition(maxExpanded,charm,64) &&
    !CharStore.AllowedBagPosition(maxExpanded,charm,65),
    "existing expansion rules are retained, with no cross-tab move");
Check(CharStore.CategoryRange(ordinary)==(9,64) && CharStore.WornSlotForEquipment(ordinary)==13 &&
    CharStore.SeparateCopies(ordinary) && !CharStore.AllowedBagPosition(empty,ordinary,65) &&
    !CharStore.AllowedBagPosition(empty,3033,9),
    "ordinary equipment and fixed material rules remain unchanged");

var grants=CharStore.GetInventory(empty);
Check(CharStore.PlaceInBag(empty,grants,charm,2,out _) &&
    grants.Where(i=>i.ItemId==charm).Select(i=>i.Slot).OrderBy(i=>i).SequenceEqual(new[]{9,10}) &&
    grants.Where(i=>i.ItemId==charm).All(i=>i.Count==1),
    "existing receipt planner reserves two distinct equipment slots for two charms");

var first=Row("""
{
 "inventory":[[3,400360007,1],[9,400360007,1],[10,100060745,1]],
 "durability":{"3":61,"9":27,"10":50},
 "equipment_craft":{"3":{"Item":400360007,"Value":111,"Future":"one"},"9":{"Item":400360007,"Value":222,"Future":"two"},"10":{"Item":100060745,"Value":333}},
 "change_ability":{"3":{"mark":"first"},"9":{"mark":"second"}},
 "unsealed":{"3":{"count":1,"ids":[1],"future":12},"9":{"count":1,"ids":[2]}}
}
""");
static List<(int Slot,long ItemId,long Count)> Swap(CharRow row,int a,int b) =>
    CharStore.GetInventory(row).Select(i=>i.Slot==a?(b,i.ItemId,i.Count):
        i.Slot==b?(a,i.ItemId,i.Count):i).ToList();
static string? Plan(CharRow row,int a,int b) =>
    CharStore.PlanBagMove(row,Swap(row,a,b),a,b,moveEquipment:true,stacking:false);
string[] records=["durability","equipment_craft","change_ability","unsealed"];
var before=JsonNode.Parse(first.StateJson)!;
var swapped=Plan(first,3,9);
Check(swapped!=null,"production atomic move planner accepts exchange of independent equal-ID charm items");
var after=JsonNode.Parse(swapped!)!;
Check(records.All(name=>JsonNode.DeepEquals(before[name]!["3"],after[name]!["9"]) &&
                    JsonNode.DeepEquals(before[name]!["9"],after[name]!["3"])) &&
    JsonNode.DeepEquals(before["equipment_craft"]!["10"],after["equipment_craft"]!["10"]) &&
    JsonNode.DeepEquals(before["durability"]!["10"],after["durability"]!["10"]),
    "durability, craft/enchant, ability and unsealed data follow each separate instance; unrelated slot untouched");
var same=first with {StateJson=swapped!};
Check(CharStore.GetInventory(same).OrderBy(i=>i.Slot).SequenceEqual(CharStore.GetInventory(first).OrderBy(i=>i.Slot)) &&
    CharStore.GetInventory(same).Count(i=>i.ItemId==charm)==2 && CharStore.GetInventory(same).Where(i=>i.ItemId==charm).All(i=>i.Count==1),
    "equal-ID exchange does not stack or lose either charm");
Check(JsonNode.DeepEquals(JsonNode.Parse(first.StateJson),before),"planning never mutates original character row");

var emptyTarget=Plan(first,3,40);
Check(emptyTarget!=null,"production move plan accepts original equipment slot 40");
var moved=JsonNode.Parse(emptyTarget!)!;
Check(records.All(name=>moved[name]!["3"]==null &&
    JsonNode.DeepEquals(before[name]!["3"],moved[name]!["40"])) &&
    CharStore.GetInventory(first with {StateJson=emptyTarget!}).Any(i=>i.Slot==40 && i.ItemId==charm && i.Count==1),
    "empty target moves every per-slot record and clears source atomically");
var withExpansion=first with {StateJson=first.StateJson.Replace("\"inventory\":","\"inventory_expansion_stage\":3,\"inventory\":")};
var to64=Plan(withExpansion,3,64);
Check(to64!=null && CharStore.GetInventory(withExpansion with {StateJson=to64!}).Any(i=>i.Slot==64 && i.ItemId==charm),
    "production plan can move the item into last unlocked expansion slot");
var back=Plan(first with {StateJson=emptyTarget!},40,3);
Check(back!=null && records.All(name=>JsonNode.DeepEquals(before[name]!["3"],JsonNode.Parse(back!)![name]!["3"])),
    "round-trip equipment to quickbar preserves all original instance attributes");
var normalPlan=Plan(first,10,11);
Check(normalPlan!=null && JsonNode.DeepEquals(before["equipment_craft"]!["10"],JsonNode.Parse(normalPlan!)!["equipment_craft"]!["11"]),
    "ordinary equipment still uses the same original move planner");

var lockedRoot=JsonNode.Parse(first.StateJson)!.AsObject();
lockedRoot["inventory_locks"]=new JsonObject {["3"]=true};
var locked=first with {StateJson=lockedRoot.ToJsonString()};
Check(Plan(locked,3,40)==null,"original atomic planner refuses locked source");
lockedRoot["inventory_locks"]=new JsonObject {["40"]=true};
var lockedTarget=first with {StateJson=lockedRoot.ToJsonString()};
Check(Plan(lockedTarget,3,40)==null,"original atomic planner refuses locked destination");
var corrupt=Swap(first,3,40);corrupt.Add((12,ordinary,1));
Check(CharStore.PlanBagMove(first,corrupt,3,40,true,false)==null,
    "atomic planner rejects changes at unrelated slots");

const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
var folder=Path.Combine(Path.GetTempPath(),"cn100-charm-plan-"+Guid.NewGuid().ToString("N"));
try
{
    var game=new GameServer(new AppConfig(),null!,new FileLog(folder));
    var move=typeof(GameServer).GetMethod("MoveRearrangeItemspace",flags)!;
    var wear=typeof(GameServer).GetMethod("MoveEquipmentItemspace",flags)!;
    static bool Rejected(object outcome,string expected)
    {
        return !(bool)outcome.GetType().GetProperty("Ok")!.GetValue(outcome)! &&
            ((string)outcome.GetType().GetProperty("Error")!.GetValue(outcome)!).Contains(expected);
    }
    bool RejectMove(CharRow row,ushort destination,uint code,uint qty,string expected)
    {
        var s=new GameSession{Selected=row,Account=row.AccountId,Authed=true,Phase="Town"};
        var result=move.Invoke(game,[s,(ushort)3,(uint)charm,destination,code,qty,true])!;
        return Rejected(result,expected) && s.Selected==row;
    }
    Check(RejectMove(first,41,0,1,"cannot move to slot 41") &&
        RejectMove(first,65,0,1,"cannot move to slot 65") &&
        RejectMove(first,2,0,1,"reserved backpack position"),
        "actual C19 internal move rejects locked expansion, other tab and reserved slot before save");
    Check(RejectMove(locked,40,0,1,"reserved backpack position") &&
        RejectMove(lockedTarget,40,0,1,"reserved backpack position"),
        "actual C19 internal move rejects source/destination lock before save");
    Check(RejectMove(first,9,0,1,"bag positions changed"),
        "actual C19 rejects stale destination item identity");
    Check(RejectMove(first,9,(uint)charm,2,"not stackable") &&
        RejectMove(Row("""{"inventory":[[3,400360007,2]]}"""),9,0,1,"not stackable"),
        "actual C19 cannot stack two charm copies or merge a malformed old stack");
    var wearSession=new GameSession{Selected=first,Account=first.AccountId,Authed=true,Phase="Town"};
    var worn=wear.Invoke(game,[wearSession,(byte)0,(ushort)3,(uint)charm,ushort.MaxValue,0u,1u])!;
    Check(Rejected(worn,"no equipment") && wearSession.Selected==first,
        "actual equipment move does not accept charm as a supported worn item");
}
finally {Directory.Delete(folder,recursive:true);}

var validate=typeof(CharStore).GetMethod("ValidateDisassemblyTargets",BindingFlags.Static|BindingFlags.NonPublic)!;
bool Disjoint(CharRow row,out string reason)
{
    object?[] args=[row,new ushort[]{9},CharStore.GetInventory(row),JsonNode.Parse(row.StateJson)!.AsObject(),null];
    bool ok=(bool)validate.Invoke(null,args)!;
    reason=(string)args[4]!;
    return ok;
}
Check(!Disjoint(Row("""{"inventory":[[9,400360007,1]]}"""),out string reason) && reason.Contains("纹章"),
    "central disassembly validator does not authorize newly relocated charm");
Check(Disjoint(Row("""{"inventory":[[9,100060745,1]]}"""),out _),
    "ordinary original equipment disassembly validation remains allowed");
Console.WriteLine($"Native charm bag contract: {checks} assertions passed (actual classification/C19 reject checks/atomic move planning; no real client, MySQL or positive persisted C19).");
