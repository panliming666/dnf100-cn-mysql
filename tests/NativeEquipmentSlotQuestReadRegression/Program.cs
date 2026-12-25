using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Original equipment-slot quest descriptions and progress reads only.
// Immutable synthetic snapshots, no acceptance, unlock, hand-in, reward,
// payment, material refinement, account operation, database or client.
int checks=0;
void Check(bool valid,string label)
{
    if(!valid)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(uint Quest,uint Previous,int Level,int Bit,int[] Requirements)[] rules=[
    (649,674,60,1,[0,150000,3033,1000,3036,1000]),
    (650,675,65,2,[0,400000,3034,1000,3035,1000]),
    (2636,2635,90,16,[0,500000,3034,1000,3033,1000,3035,1000,3036,1000,10158964,5]),
    (676,649,60,0,[3037,100]),
    (677,650,65,0,[3037,200]),
    (2711,2636,90,0,[3037,300])
];
Check(CharStore.FixedCubeSlot(3033)==363&&CharStore.FixedCubeSlot(3034)==364&&
    CharStore.FixedCubeSlot(3035)==365&&CharStore.FixedCubeSlot(3036)==366&&CharStore.FixedCubeSlot(3037)==367,
    "actual native fixed crystal positions");
CharRow Fixture(uint quest,uint previous,int level,int[] requirements,int omitted=-1,int locked=-1,bool completedPrior=true)
{
    var root=JsonNode.Parse(CharStore.NewState(0,level,0))!.AsObject();
    root["tutorial_finished"]=true;root["ex_equip_slot_stat"]=0;
    root["accepted_quests"]=JsonSerializer.SerializeToNode(new[]{quest});
    root["completed_quests"]=JsonSerializer.SerializeToNode(completedPrior?new[]{previous}:Array.Empty<uint>());
    var prepare=new CharRow(1,"synthetic_native_slot_quest",0,"槽位任务审",level,0,root.ToJsonString());
    var inv=new JsonArray();
    var lockRows=new JsonObject();
    var used=new HashSet<int>();
    root["gold"]=0;
    for(int i=0;i<requirements.Length/2;i++)
    {
        long item=requirements[2*i];int quantity=requirements[2*i+1]-(i==omitted?1:0);
        if(item==0){root["gold"]=quantity;continue;}
        if(quantity==0)continue;
        int slot=CharStore.FixedCubeSlot(item);
        if(slot<0)
        {
            // Only the currently implemented legal bag accessor is used here;
            // this test does not claim an independently extracted STK category.
            var range=CharStore.BagRange(prepare,item);
            slot=Enumerable.Range(range.Start,range.End-range.Start+1).First(s=>!used.Contains(s)&&
                CharStore.AllowedBagPosition(prepare,item,s));
        }
        if(!used.Add(slot))throw new InvalidOperationException("synthetic slot collision");
        inv.Add(new JsonArray(slot,item,quantity));
        if(i==locked)lockRows[slot.ToString()]=true;
    }
    root["inventory"]=inv;
    if(lockRows.Count>0)root["inventory_locks"]=lockRows;
    return prepare with{StateJson=root.ToJsonString()};
}
void Read(CharRow row,uint quest,uint mask,string label)
{
    string snapshot=row.StateJson;
    var active=CharStore.GetAcceptedQuests(row);
    Check(QuestCollectionDrops.Remaining(row,quest)==mask&&CharStore.QuestRemaining(row,quest)==mask&&
        CharStore.TryQuestRemainingWire(row,quest,out var wire)&&wire==mask&&
        CharStore.GetEquipSlotStat(row)==0&&!CharStore.GetCompletedQuests(row).Contains(quest),
        label+" exact objective mask; read never opens an equipment slot or completes quest");
    Check(QuestCatalog.EffectiveAccepted(row,active).SequenceEqual(new[]{quest}),label+" actual active quest projection");
    byte[] n561=Packets.ActiveQuestList(active,row);
    byte[]? c33=Packets.QuestTriggerProgress(row,(ushort)quest);
    Check(n561.Length==10&&BinaryPrimitives.ReadUInt32LittleEndian(n561)==1&&
        BinaryPrimitives.ReadUInt16LittleEndian(n561.AsSpan(4))==quest&&
        BinaryPrimitives.ReadUInt32LittleEndian(n561.AsSpan(6))==mask&&
        c33 is {Length:7}&&c33[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(c33.AsSpan(1))==quest&&
        BinaryPrimitives.ReadUInt32LittleEndian(c33.AsSpan(3))==mask&&row.StateJson==snapshot,
        label+" actual native N561/C33 progress encoding and unchanged synthetic snapshot");
}
using var catalogueStream=typeof(QuestCatalog).Assembly.GetManifestResourceStream(typeof(QuestCatalog).Assembly.GetManifestResourceNames().Single(n=>n.EndsWith(".quest-catalog.json")||n=="quest-catalog.json"))!;
using var catalogue=JsonDocument.Parse(catalogueStream);
foreach(var (quest,previous,level,bit,requirements) in rules)
{
    var definition=QuestCollectionDrops.Get(quest);
    Check(definition!=null&&definition.Requirements.SequenceEqual(requirements)&&definition.Rules.Length==0&&
        QuestCatalog.EquipSlotBit(quest)==bit,
        "actual native material description and original equipment unlock-bit metadata "+quest);
    var ready=Fixture(quest,previous,level,requirements);
    var original=catalogue.RootElement.EnumerateArray().Single(q=>q.GetProperty("Id").GetUInt32()==quest);
    Check(original.GetProperty("Min").GetInt32()==level&&
        original.GetProperty("Previous").EnumerateArray().Select(v=>v.GetUInt32()).SequenceEqual(new[]{previous})&&
        QuestCatalog.CharacterEligible(ready,quest)&&QuestCatalog.RequirementsMet(ready,quest)&&
        !QuestCatalog.RequirementsMet(Fixture(quest,previous,level,requirements,completedPrior:false),quest),
        "actual source minimum level (offer metadata, not CharacterEligible) and previous-step boundary "+quest);
    for(int i=0;i<requirements.Length/2;i++)
    {
        long item=requirements[2*i];
        Check(QuestCollectionDrops.Held(ready,item)==requirements[2*i+1],
            "actual original sufficient quantity read "+quest+"/"+item);
        var shortOne=Fixture(quest,previous,level,requirements,omitted:i);
        Read(shortOne,quest,1u<<i,"short by one "+quest+"/"+item);
        if(CharStore.FixedCubeSlot(item)>=0)
        {
            var locked=Fixture(quest,previous,level,requirements,locked:i);
            Check(CharStore.LockedInBag(locked,CharStore.FixedCubeSlot(item))&&QuestCollectionDrops.Held(locked,item)==0,
                "actual locked original stack not counted as available "+quest+"/"+item);
            Read(locked,quest,1u<<i,"locked exact sufficient stack "+quest+"/"+item);
        }
    }
    Read(ready,quest,0,"all original requirements met "+quest);
}
Console.WriteLine($"Native equipment-slot quest read: {checks} assertions passed; pure original description and mask encoding, no acceptance or unlock.");
