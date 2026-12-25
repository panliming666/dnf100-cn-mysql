using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Read-only original resource/quest-counter oracle. No database, reward,
// hand-in, combat or actual client operation.
const uint parent=3458,first=3472,collection=3473,prior=3457;
const long material=10164800;
int checks=0;
void Check(bool result,string label)
{
    if(!result)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
Check(EpicQuests.RequiredSubs(parent).SequenceEqual(new[]{first,collection})&&
    EpicQuests.NeedsAllSteps(parent)&&EpicQuests.ParentOf(first)==parent&&EpicQuests.ParentOf(collection)==parent&&
    EpicQuests.GetHunt(first)?.Targets is [{Dungeon:158,Monster:65031,Count:25},{Dungeon:158,Monster:70176,Count:1}]&&
    QuestCollectionDrops.Get(collection) is { } def&&def.Requirements.SequenceEqual(new[]{10164800,3})&&def.Rules.Length==0,
    "actual native Albert parent3458 two sequential steps, hunt and exact collection item/count");
Check(QuestRewards.CategoryRange(material)==(177,232)&&CharStore.CategoryRange(material)==(177,232)&&
    QuestCollectionDrops.Required(QuestCollectionDrops.Get(collection)).Count==1&&
    QuestCollectionDrops.Required(QuestCollectionDrops.Get(collection))[material]==3,
    "actual native quest item category177..232, no guessed material type");
CharRow Snapshot(long a,long b,bool lockSecond=false,bool priorStep=true)
{
    var root=JsonNode.Parse(CharStore.NewState(0,56,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["completed_quests"]=JsonSerializer.SerializeToNode(priorStep?new[]{prior,first}:new[]{prior});
    root["accepted_quests"]=JsonSerializer.SerializeToNode(priorStep?new[]{parent,collection}:new[]{parent,first,collection});
    var inv=new JsonArray();
    if(a>0)inv.Add(new JsonArray(177,material,a));
    if(b>0)inv.Add(new JsonArray(178,material,b));
    root["inventory"]=inv;
    if(lockSecond)root["inventory_locks"]=new JsonObject{["178"]=true};
    return new CharRow(1,"synthetic_native_albert",0,"阿尔伯特审",56,0,root.ToJsonString());
}
void Projection(CharRow row,long held,uint mask,string label)
{
    string original=row.StateJson;
    var active=CharStore.GetAcceptedQuests(row);
    var done=CharStore.GetCompletedQuests(row);
    Check(QuestCatalog.CharacterEligible(row,parent)&&QuestCatalog.CharacterEligible(row,collection)&&
        QuestCatalog.RequirementsMet(row,parent)&&EpicQuests.NextStep(parent,done)==collection&&
        EpicQuests.CanUseStep(collection,active,done)&&QuestCatalog.EffectiveAccepted(row,active).SequenceEqual(new[]{parent,collection}),
        label+" actual eligible next collection step");
    Check(CharStore.AllowedBagPosition(row,material,177)&&CharStore.AllowedBagPosition(row,material,178)&&
        QuestCollectionDrops.Held(row,material)==held&&QuestCollectionDrops.Remaining(row,collection)==mask&&
        CharStore.QuestRemaining(row,collection)==mask&&CharStore.TryQuestRemainingWire(row,collection,out uint progress)&&progress==mask&&
        CharStore.QuestRemaining(row,parent)==1&&!EpicQuests.QuestClearReady(row,parent),
        label+" actual unlocked material count, exact remaining mask, parent still not completed");
    byte[] n561=Packets.ActiveQuestList(QuestCatalog.EffectiveAccepted(row,active),row);
    byte[]? c33=Packets.QuestTriggerProgress(row,(ushort)collection);
    Check(n561.Length==16&&BinaryPrimitives.ReadUInt32LittleEndian(n561)==2&&
        BinaryPrimitives.ReadUInt16LittleEndian(n561.AsSpan(4))==parent&&BinaryPrimitives.ReadUInt32LittleEndian(n561.AsSpan(6))==1&&
        BinaryPrimitives.ReadUInt16LittleEndian(n561.AsSpan(10))==collection&&BinaryPrimitives.ReadUInt32LittleEndian(n561.AsSpan(12))==mask&&
        c33 is {Length:7}&&c33[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(c33.AsSpan(1))==collection&&
        BinaryPrimitives.ReadUInt32LittleEndian(c33.AsSpan(3))==mask&&row.StateJson==original,
        label+" actual production N561/C33 encoder with no state mutation");
}
Projection(Snapshot(2,0),2,1,"two in single legal quest stack");
Projection(Snapshot(3,0),3,0,"three in single legal quest stack");
Projection(Snapshot(2,1),3,0,"three across two legal quest stacks");
Projection(Snapshot(1,3),4,0,"surplus across two legal quest stacks");
var locked=Snapshot(2,1,true);
Check(CharStore.LockedInBag(locked,178),"native lock excludes the second quest item stack");
Projection(locked,2,1,"second stack locked despite physical three items");
var early=Snapshot(3,0,false,false);
var earlyActive=CharStore.GetAcceptedQuests(early);var earlyDone=CharStore.GetCompletedQuests(early);
Check(EpicQuests.NextStep(parent,earlyDone)==first&&!EpicQuests.CanUseStep(collection,earlyActive,earlyDone)&&
    QuestCatalog.EffectiveAccepted(early,earlyActive).SequenceEqual(new[]{parent,first})&&
    !EpicQuests.QuestClearReady(early,parent),
    "enough materials do not expose or complete a later step before the actual previous hunt");
byte[] earlyWire=Packets.ActiveQuestList(QuestCatalog.EffectiveAccepted(early,earlyActive),early);
Check(earlyWire.Length==16&&BinaryPrimitives.ReadUInt32LittleEndian(earlyWire)==2&&
    BinaryPrimitives.ReadUInt16LittleEndian(earlyWire.AsSpan(4))==parent&&
    BinaryPrimitives.ReadUInt16LittleEndian(earlyWire.AsSpan(10))==first,
    "actual N561 contains only the active parent and first hunt, not the premature collection step");
Console.WriteLine($"Native Albert collection count: {checks} assertions passed; read-only production source projections, no completion or reward.");
