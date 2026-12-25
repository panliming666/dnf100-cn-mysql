using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Original title/clone avatar eligibility and expiry reading only. These
// are immutable synthetic snapshots, not an equip, purchase, reward,
// quest acceptance or hand-in, and no database/client is used.
const uint quest=6582;
const int job=0;
long[] rare=[42601,42603,42605,42609,42611,42615,42607,42613];
long[] unique=[401550201,401560132,401570103,401500167,401510140,401540137,401520116,401530110];
const long ordinary=39032;
int checks=0;
void Check(bool value,string label)
{
    if(!value)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
for(int slot=0;slot<8;slot++)
{
    var r=AvatarCraftCatalog.Find(job,rare[slot]);
    var u=AvatarCraftCatalog.Find(job,unique[slot]);
    Check(r is {Grade:3,Jobs:513}&&u is {Grade:4,Jobs:513}&&r.Part==slot&&u.Part==slot&&
        CharStore.AvatarWornSlot(rare[slot])==slot&&CharStore.AvatarWornSlot(unique[slot])==slot,
        "actual source male-swordman/dark-knight clone templates and original part "+slot);
}
Check(AvatarCraftCatalog.Find(job,ordinary) is {Grade:2,Part:0,Jobs:513}&&
    CharStore.AvatarWornSlot(ordinary)==0&&TitleBook.Handles(quest),
    "actual source advanced non-clone replacement and title objective");
long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
CharRow Fixture(long[][] worn,long[][]? bag=null)
{
    var root=JsonNode.Parse(CharStore.NewState(job,100,0))!.AsObject();
    root["tutorial_finished"]=true;
    root["accepted_quests"]=JsonSerializer.SerializeToNode(new[]{quest});
    root["completed_quests"]=new JsonArray();
    root["worn_avatars"]=JsonSerializer.SerializeToNode(worn);
    root["avatar_inventory"]=JsonSerializer.SerializeToNode(bag??Array.Empty<long[]>());
    return new CharRow(1,"synthetic_native_clone_title",0,"克隆称号审",100,job,root.ToJsonString());
}
// Use original ability default, never fabricate a selectable appearance option.
long[] Piece(int slot,long item,int period=3,long started=0)=>[slot,item,period,started,AvatarOptionRules.Default(item)];
long[][] Full(long[] ids)=>ids.Select((id,slot)=>Piece(slot,id)).ToArray();
void Projection(CharRow row,uint missing,string label)
{
    string original=row.StateJson;
    var active=CharStore.GetAcceptedQuests(row);
    Check(QuestCatalog.CharacterEligible(row,quest)&&QuestCatalog.RequirementsMet(row,quest)&&
        QuestCatalog.EffectiveAccepted(row,active).SequenceEqual(new[]{quest})&&
        CharStore.GetWornAvatars(row).All(p=>AvatarOptionRules.CanWear(row,p.ItemId,p.Ability)),
        label+" original eligible title and model-compatible read snapshot");
    Check(TitleBook.Remaining(row,quest)==missing&&CharStore.QuestRemaining(row,quest)==missing&&
        CharStore.TryQuestRemainingWire(row,quest,out var wire)&&wire==missing,
        label+" actual native missing worn clone count");
    var n561=Packets.ActiveQuestList(active,row);
    var c33=Packets.QuestTriggerProgress(row,(ushort)quest);
    Check(n561.Length==10&&BinaryPrimitives.ReadUInt32LittleEndian(n561)==1&&
        BinaryPrimitives.ReadUInt16LittleEndian(n561.AsSpan(4))==quest&&
        BinaryPrimitives.ReadUInt32LittleEndian(n561.AsSpan(6))==missing&&
        c33 is {Length:7}&&c33[0]==1&&BinaryPrimitives.ReadUInt16LittleEndian(c33.AsSpan(1))==quest&&
        BinaryPrimitives.ReadUInt32LittleEndian(c33.AsSpan(3))==missing&&row.StateJson==original,
        label+" actual original progress encoders and no snapshot mutation");
}
Projection(Fixture(Full(rare)),0,"eight permanent grade3 clone pieces");
Projection(Fixture(Full(unique)),0,"eight permanent grade4 clone pieces");
var mixed=Full(rare);mixed[0]=Piece(0,unique[0],1,now-86400);mixed[1]=Piece(1,unique[1],2,now-86400);
Projection(Fixture(mixed),0,"valid mixed clone grades and native 7/30-day durations");
var expired=Full(rare);expired[0]=Piece(0,unique[0],1,now-8*86400);
Projection(Fixture(expired),1,"one expired worn seven-day clone");
var expired2=Full(rare);expired2[0]=Piece(0,rare[0],2,now-31*86400);
Projection(Fixture(expired2),1,"one expired worn thirty-day clone");
var replacement=Full(rare);replacement[0]=Piece(0,ordinary);
Projection(Fixture(replacement),1,"legitimate advanced ordinary avatar does not satisfy clone criterion");
var missingPart=Full(rare).Skip(1).ToArray();
Projection(Fixture(missingPart,[[0,rare[0],3,0,1,AvatarOptionRules.Default(rare[0])]]),1,
    "eighth clone in avatar bag is not worn");
// Exact timestamp boundaries are tested at an explicit fixed time,
// independently of the current-time title reader above.
const long start=1800000000;
foreach(var sample in new[]{(Period:1,Days:7),(Period:2,Days:30)})
{
    long end=start+sample.Days*86400L;
    var last=Packets.AvatarExpiry(sample.Period,start,end-1);
    var due=Packets.AvatarExpiry(sample.Period,start,end);
    var passed=Packets.AvatarExpiry(sample.Period,start,end+1);
    Check(last==(1u,(uint)end)&&due==(uint.MaxValue,(uint)end)&&passed==due,
        "actual original period "+sample.Period+" last second, exact expiry and later sentinel");
    var lastRow=Packets.AvatarRow168(0,rare[0],sample.Period,start,AvatarOptionRules.Default(rare[0]),end-1);
    var dueRow=Packets.AvatarRow168(0,rare[0],sample.Period,start,AvatarOptionRules.Default(rare[0]),end);
    Check(lastRow.Length==168&&dueRow.Length==168&&BinaryPrimitives.ReadUInt32LittleEndian(lastRow.AsSpan(5))==rare[0]&&
        BinaryPrimitives.ReadUInt32LittleEndian(lastRow.AsSpan(9))==1&&
        BinaryPrimitives.ReadUInt32LittleEndian(dueRow.AsSpan(9))==uint.MaxValue&&
        BinaryPrimitives.ReadUInt32LittleEndian(lastRow.AsSpan(59))==end&&
        BinaryPrimitives.ReadUInt32LittleEndian(dueRow.AsSpan(59))==end,
        "actual original avatar row carries countdown/expired marker without moving original deadline");
}
Check(Packets.AvatarExpiry(3,start,start+365*86400L)==(0u,0u),
    "native permanent avatar carries no countdown or expiry date");
Console.WriteLine($"Native clone-title expiry read: {checks} assertions passed; pure original metadata/count and expiry projection only, no completion.");
