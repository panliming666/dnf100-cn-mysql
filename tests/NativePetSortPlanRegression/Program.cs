using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
int checks=0;
void Check(bool pass,string label)
{
    if(!pass)throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
CharRow Fixture()
{
    // Original creature/egg templates, two equal-template distinct serials,
    // an opaque locked row, actual artifact/food and equipped creature.
    var pets=new PetItem[]{
        new(30,63000,102,"乙",7,14,71),
        new(160,63500,701),
        new(9,63000,101,"甲",5,8,62,EnchantCard:123,EnchantStage:1) {ExpHundredths=17},
        new(1,63008,104,"旧锁"),
        new(50,63006,103),
        new(216,25,20),
        new(1000,63003,100,"穿戴",4,5,90),
        new(1027,63501,702)
    };
    var raw=JsonSerializer.SerializeToNode(pets)!.AsArray();
    raw[3]!["Locked"]=true;
    raw[3]!["FutureDetail"]=new JsonArray(12,"keep");
    var root=new JsonObject
    {
        ["pet_inventory"]=raw,
        ["pet_quest_serial"]=new JsonObject{["2105"]=100},
        ["pet_supply_until"]=new JsonObject{["25"]=123456},
        ["gold"]=4321,["inventory"]=new JsonArray(new JsonArray(121,3300,9)),
        ["grow_type"]=1,["skills"]=new JsonArray(new JsonArray(174,1,0),new JsonArray(38,1,1)),
        ["unrelated"]=new JsonObject{["keep"]=true}
    };
    root[SkillSwitchCN.Key]=JsonSerializer.SerializeToNode(new SkillSwitchCN.Loadout(38,[
        new SkillSwitchCN.Part(26,7,30,63000,102)]));
    root[SkillSwitchCN.Key]!["FutureRoot"]="retain";
    root[SkillSwitchCN.Key]!["Parts"]![0]!["FuturePart"]="retain";
    return new CharRow(1,"synthetic-pets",0,"宠物排序",100,0,root.ToJsonString());
}
CharRow Edit(CharRow row,Action<JsonObject> edit)
{
    var root=JsonNode.Parse(row.StateJson)!.AsObject();
    edit(root);return row with {StateJson=root.ToJsonString()};
}
string? Plan(CharRow row)=>CharStore.PlanPetInventorySort(row);
Check(PetProgress.Known(63000) && PetProgress.Known(63006) && PetArtifacts.Items.ContainsKey(63500),
    "real original pet, egg and artifact definitions");
var row=Fixture();
var original=row.StateJson;
var initial=PetInventory.Read(row);
var planned=Plan(row)??throw new InvalidOperationException("valid pet sort plan failed");
var after=row with {StateJson=planned};
var moved=PetInventory.Read(after);
Check(moved.Select(p=>(p.Serial,p.Slot)).SequenceEqual(initial.Select(p=>(p.Serial,p.Slot switch
    {9=>0,30=>2,50=>3,_=>p.Slot}))),"slot-order compaction with anchored slot1, independent equal-template pets and egg");
Check(moved.SequenceEqual(initial.Select(p=>p with {Slot=p.Slot switch{9=>0,30=>2,50=>3,_=>p.Slot}})),
    "all typed pet identity and attributes, worn, artifacts, food preserved");
Check(row.StateJson==original,"plan leaves original row untouched");
var beforeJson=JsonNode.Parse(original)!.AsObject();
var afterJson=JsonNode.Parse(planned)!.AsObject();
var beforePets=beforeJson["pet_inventory"]!.AsArray();
var afterPets=afterJson["pet_inventory"]!.AsArray();
for(int i=0;i<beforePets.Count;i++)beforePets[i]!["Slot"]=afterPets[i]!["Slot"]!.DeepClone();
beforeJson[SkillSwitchCN.Key]!["Parts"]![0]!["Slot"]=2;
Check(JsonNode.DeepEquals(beforeJson,afterJson),
    "raw complete rows, unknown locked detail, pet quest/cooldown, unrelated state and BUFF reference preserved; only mapped slots differ");
Check(SkillSwitchCN.Read(after)!.Parts.Single() is {Slot:2,Mark:102,Item:63000,Target:26,List:7},
    "exact serial 102 BUFF reference follows actual moved pet, not identical template serial101");
Check(Plan(after)==after.StateJson,"already sorted replay is byte exact no-op");
Check(Plan(new CharRow(2,"synthetic-pets",0,"空宠物",1,0,"{}"))=="{}","empty original has no new inventory state");
Check(Plan(Edit(row,r=>r["pet_locks"]=new JsonObject{["9"]=true}))==null,"unknown slot lock map rejects without planning");
Check(Plan(Edit(row,r=>r[SkillSwitchCN.Key]!["Parts"]![0]!["Mark"]=101))==null,
    "stale same-template different-serial registration rejects, not rebound");
Check(Plan(Edit(row,r=>r["pet_inventory"]!.AsArray()[0]!["Item"]=4294967294u))==null,
    "unknown creature template is not granted new movement permission");
Check(Plan(Edit(row,r=>r["pet_inventory"]!.AsArray()[0]!["Slot"]=9))==null &&
    Plan(Edit(row,r=>r["pet_inventory"]!.AsArray()[0]!["Serial"]=101))==null &&
    Plan(Edit(row,r=>r["pet_inventory"]!.AsArray()[0]!.AsObject().Remove("Serial")))==null,
    "duplicate slot, creature serial or missing identity rejects");
Check(Plan(Edit(row,r=>r["pet_inventory"]="broken"))==null &&
    Plan(Edit(row,r=>r["pet_inventory"]!.AsArray()[0]!["Slot"]=900))==null,
    "malformed and invalid-slot inventory rejected");
Console.WriteLine($"Native pet sort pure: {checks} assertions.");
