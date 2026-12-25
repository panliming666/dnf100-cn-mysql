using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Read-only original weapon-avatar metadata and appearance projections.
// Synthetic immutable snapshots only; no equip, purchase, gift, client,
// database, game session operation or authentication.
int checks=0;
void Check(bool valid,string label)
{
    if(!valid)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
(long Item,int[] Jobs)[] native=[
    (401600069,[0,9]),(402600059,[1]),(403600058,[7]),(404600059,[2]),
    (405600058,[5]),(406600063,[3,10]),(407600059,[8]),(408600060,[4]),
    (409600094,[6]),(412600268,[11]),(413600088,[12]),(414600082,[13]),
    (415600084,[14]),(416600071,[15])
];
Check(native.Length==14&&native.SelectMany(i=>i.Jobs).Order().SequenceEqual(Enumerable.Range(0,16)),
    "actual closed original Forest weapon-avatar families span sixteen job indices");
foreach(var (item,jobs) in native)
{
    var rule=ForestOutfits.Rules[item];
    Check(GiftCatalog.AvatarSlot(item)==10&&CharStore.AvatarWornSlot(item)==10&&
        rule.AbilityCase==0&&rule.Options.Length==0&&!AvatarOptionRules.HasGiftOptions(item)&&AvatarOptionRules.Default(item)==0,
        "actual native weapon-avatar slot and no selectable attribute "+item);
    for(int job=0;job<16;job++)
    {
        var role=new CharRow(1,"synthetic_native_weapon_avatar",0,"武装审",100,job,CharStore.NewState(job,100,0));
        Check(AvatarOptionRules.CanWear(role,item,0)==jobs.Contains(job),
            "actual native model compatibility "+item+" job "+job);
    }
}
const uint avatar=401600069;
const int model=3; // existing native permanent saved model, not an asserted gift issuance
const long oldPurchase=1234567890;
var ordinaryGear=CharStore.StarterEquipmentForJob(0);
uint weapon=ordinaryGear.Single(x=>x.EquipSlot==11).ItemId;
Check(ordinaryGear.Count==6&&CharStore.ActorSlotForEquipSlot(10)==10&&CharStore.ActorSlotForEquipSlot(11)==12&&
    CharStore.InternalSlotForActorSlot(10)==10&&CharStore.InternalSlotForActorSlot(12)==11,
    "actual native weapon appearance and combat weapon independently mapped");
CharRow Fixture(bool wears)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    var gear=ordinaryGear.Select(i=>new long[]{i.EquipSlot,i.ItemId}).ToList();
    if(wears)gear.Insert(0,new long[]{10,avatar});
    root["equipment"]=JsonSerializer.SerializeToNode(gear);
    root["worn_avatars"]=JsonSerializer.SerializeToNode(wears?new[]{new long[]{10,avatar,model,oldPurchase,0}}:Array.Empty<long[]>());
    return new CharRow(1,"synthetic_native_weapon_avatar",0,"武装审",100,0,root.ToJsonString());
}
var without=Fixture(false);
var withAvatar=Fixture(true);
var actual=CharStore.GetWornAvatars(withAvatar).Single();
Check(actual==(10,(long)avatar,model,oldPurchase,0)&&
    CharStore.GetEquipment(withAvatar).Count==7&&CharStore.GetEquipment(withAvatar).Contains((10,avatar))&&
    CharStore.GetEquipment(withAvatar).Contains((11,weapon))&&
    CharStore.EquipmentForClient(withAvatar).Contains((10,avatar))&&CharStore.EquipmentForClient(withAvatar).Contains((11,weapon)),
    "actual existing saved permanent avatar and combat weapon read as independent positions");
uint U32(byte[] bytes,int at)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at));
ushort U16(byte[] bytes,int at)=>BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at));
byte[] Mode1(CharRow row,byte[] template)=>Packets.Mode1Dynamic(CharStore.EquipmentForClient(row),
    Array.Empty<(int Skill,int Level)>(),0,template,CharStore.GetWornAvatars(row),null,0,100,0);
void CheckMode1(byte[] template,string label)
{
    var baseline=Mode1(without,template);
    var packet=Mode1(withAvatar,template);
    const int start=134,avatarSize=123;
    Check(baseline[133]==6&&baseline[start]==12&&U32(baseline,start+1)==weapon&&
        packet.Length==baseline.Length+avatarSize&&packet[133]==7&&packet[start]==10&&U32(packet,start+1)==avatar&&
        U32(packet,start+5)==0&&U16(packet,start+10)==0&&U32(packet,start+39)==0,
        label+" original Mode1 permanent weapon-avatar 123B row has zero value/expiry, even for old stored purchase time");
    Check(packet[start+avatarSize]==12&&U32(packet,start+avatarSize+1)==weapon&&
        packet.AsSpan(0,133).SequenceEqual(baseline.AsSpan(0,133))&&
        packet.AsSpan(start+avatarSize).SequenceEqual(baseline.AsSpan(start)),
        label+" real combat weapon and every subsequent native gear/tail row stay unchanged");
}
CheckMode1(S100LogBytes.TownUserInfo549,"town");
CheckMode1(S100LogBytes.DungeonOp2_549,"dungeon");
// Direct invocation of the production stateless scene-summary encoder only,
// not the game handler, no actual connection or selected user account.
var summary=typeof(GameServer).GetMethod("FillTownAvatarSummary",BindingFlags.Static|BindingFlags.NonPublic)!;
byte[] Mode0(CharRow row,byte[] template)=>(byte[])summary.Invoke(null,new object[]{template.ToArray(),new GameSession{Selected=row}})!;
void CheckMode0(byte[] template,string label)
{
    var baseline=Mode0(without,template);
    var packet=Mode0(withAvatar,template);
    const int rows=161,visual=rows+10*25,combat=rows+12*25;
    Check(packet.Length==637&&baseline.Length==637&&U32(packet,147)==4&&packet[visual]==10&&packet[combat]==12&&
        U32(baseline,visual+1)==uint.MaxValue&&U32(packet,visual+1)==avatar&&
        U32(baseline,combat+1)==weapon&&U32(packet,combat+1)==weapon&&
        packet.AsSpan(0,visual+1).SequenceEqual(baseline.AsSpan(0,visual+1))&&
        packet.AsSpan(visual+5).SequenceEqual(baseline.AsSpan(visual+5)),
        label+" actual Mode0 original weapon-avatar and combat model remain separate; only visual item changes");
}
CheckMode0(S100LogBytes.TownUserInfo637,"town");
CheckMode0(S100LogBytes.DungeonOp2_637,"dungeon");
Check(Packets.AvatarExpiry(model,oldPurchase,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==(0u,0u)&&
    CharStore.GetWornAvatars(withAvatar).Single()==actual&&
    CharStore.GetEquipment(without).SequenceEqual(ordinaryGear)&&
    CharStore.GetEquipment(withAvatar).Contains((11,weapon)),
    "read-only projections preserve original old timestamp and do not replace combat gear");
Console.WriteLine($"Native weapon avatar projection: {checks} assertions passed; pure original metadata, stored permanent model and Mode0/Mode1 only.");
