using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using FreshRoot;

// Read-only native pet appearance projection. Synthetic in-memory snapshots,
// no pet equip/grant/enchant action, database, actual client or user state.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
const uint battleTemplate=400990669,skinTemplate=63000,battleSerial=91001,skinSerial=91002,bead=490025635,card=490025636;
int checks=0;
void Check(bool condition,string label)
{
    if(!condition)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
Check(PetProgress.Definition(battleTemplate) is {Kind:10602,Egg:false,Start:1}&&
    PetProgress.Definition(skinTemplate) is {Kind:1,Egg:false,Start:1}&&
    PetBeads.Rules.Value.TryGetValue(bead,out var rule)&&rule.Card==card&&rule.Targets.Contains((long)battleTemplate),
    "original two native pet forms and previously verified exact original battle-pet enchant metadata");
var battle=PetProgress.New(1000,battleTemplate,battleSerial) with{Name="战宠",EnchantCard=card,EnchantStage=0};
var skin=PetProgress.New(1001,skinTemplate,skinSerial) with{Name="外观"};
CharRow Fixture(bool appearance)
{
    var root=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    if(appearance)root["ex_equip_slot_stat"]=32; // existing native slot33 opening bit
    string state=PetInventory.Write(root.ToJsonString(),appearance?new[]{battle,skin}:new[]{battle});
    return new CharRow(1,"synthetic_native_petskin",0,"外观审",100,0,state);
}
var battleOnly=Fixture(false);var withAppearance=Fixture(true);
Check(PetProgress.Equipped(battleOnly)==battle&&PetProgress.Equipped(withAppearance)==battle&&
    (CharStore.GetEquipSlotStat(withAppearance)&32)==32&&PetInventory.Read(withAppearance).SequenceEqual(new[]{battle,skin}),
    "native selected battle identity remains combat pet even with a distinct skin slot33");
uint U32(byte[] a,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(a.AsSpan(offset));
ushort U16(byte[] a,int offset)=>BinaryPrimitives.ReadUInt16LittleEndian(a.AsSpan(offset));
byte[] name=Encoding.GetEncoding(54936).GetBytes(battle.Name);
byte[] skinName=Encoding.GetEncoding(54936).GetBytes(skin.Name);
Check(!name.SequenceEqual(skinName),"distinct original native encoded synthetic names");
void Scene(byte[] source,string label)
{
    // Exact original 637B template with 4-byte source name, 14 appearance
    // records and no prior pet name. No offsets are inferred from an external client.
    const int at=545;
    Check(source.Length==637&&U32(source,147)==4&&U32(source,398)==0&&
        U32(source,at)==0&&U32(source,at+4)==0,label+" original unfilled scene template");
    foreach(var sample in new[]{(Row:battleOnly,Visual:battleTemplate,Label:"battle only"),
                                 (Row:withAppearance,Visual:skinTemplate,Label:"with skin")})
    {
        var original=(byte[])source.Clone();
        var actual=PetInventory.Scene(original,sample.Row);
        Check(actual.Length==source.Length+name.Length&&U32(actual,at)==sample.Visual&&
            U32(actual,at+4)==name.Length&&actual.AsSpan(at+8,name.Length).SequenceEqual(name)&&
            actual[at+8+name.Length]==1&&actual.AsSpan(0,at).SequenceEqual(source.AsSpan(0,at))&&
            actual.AsSpan(at+9+name.Length).SequenceEqual(source.AsSpan(at+9)),
            label+" "+sample.Label+" Mode0 visual template and actual battle name, unchanged other bytes");
    }
}
Scene(S100LogBytes.TownUserInfo637,"town");
Scene(S100LogBytes.DungeonOp2_637,"dungeon");
var gear=CharStore.StarterEquipmentForJob(0);
Check(gear.Count==6&&gear.All(g=>g.EquipSlot is >=11 and <=16),"actual six native starter gear templates for independent actor packet");
void Actor(byte[] template,string label)
{
    var basePacket=Packets.Mode1Dynamic(gear,Array.Empty<(int Skill,int Level)>(),0,template,null,null,0,100,0);
    int insertion=134+gear.Count*115;
    Check(basePacket[133]==gear.Count&&basePacket.Length>insertion&&
        gear.OrderBy(g=>g.EquipSlot).Select((g,i)=>
            basePacket[134+115*i]==CharStore.ActorSlotForEquipSlot(g.EquipSlot)&&
            U32(basePacket,135+115*i)==g.ItemId&&basePacket[134+115*i+35]==0&&basePacket[134+115*i+38]==0).All(v=>v),
        label+" original ordinary unsealed-free equipment row boundaries");
    var bare=PetInventory.Actor(basePacket,battleOnly);
    var both=PetInventory.Actor(basePacket,withAppearance);
    bool Match(byte[] packet,int offset,byte slot,PetItem item)=>
        packet[offset]==slot&&U32(packet,offset+1)==item.Item&&U32(packet,offset+5)==item.Serial&&
        U32(packet,offset+13)==item.EnchantCard&&packet[offset+17]==item.EnchantStage;
    Check(bare.Length==basePacket.Length+119&&bare[133]==gear.Count+1&&
        Match(bare,insertion,26,battle)&&bare.AsSpan(insertion+119).SequenceEqual(basePacket.AsSpan(insertion)),
        label+" Mode1 battle row26 contains its own serial and exact native card after all original equipment rows");
    Check(both.Length==basePacket.Length+238&&both[133]==gear.Count+2&&Match(both,insertion,26,battle)&&
        Match(both,insertion+119,33,skin)&&both.AsSpan(insertion+238).SequenceEqual(basePacket.AsSpan(insertion))&&
        both.AsSpan(0,133).SequenceEqual(basePacket.AsSpan(0,133))&&
        both.AsSpan(134,insertion-134).SequenceEqual(basePacket.AsSpan(134,insertion-134))&&
        both.AsSpan(insertion,119).SequenceEqual(bare.AsSpan(insertion,119)),
        label+" Mode1 independent appearance row33 cannot replace combat identity, enchant or gear/tail");
}
Actor(S100LogBytes.TownUserInfo549,"town");
Actor(S100LogBytes.DungeonOp2_549,"dungeon");
byte[] worn=PetInventory.Worn(PetInventory.Read(withAppearance),true);
Check(worn.Length==3+2*153&&worn[0]==3&&U16(worn,1)==2&&
    U16(worn,3)==26&&U32(worn,5)==battleTemplate&&U32(worn,9)==battleSerial&&U32(worn,17)==card&&worn[21]==0&&
    U16(worn,156)==33&&U32(worn,158)==skinTemplate&&U32(worn,162)==skinSerial&&U32(worn,170)==0,
    "original N13 pet worn item rows retain distinct appearance and battle serials and battle-only enchant");
Check(PetInventory.Read(withAppearance).SequenceEqual(new[]{battle,skin})&&
    PetInventory.Read(battleOnly).SequenceEqual(new[]{battle})&&PetProgress.Equipped(withAppearance)==battle,
    "all pure appearance projections leave actual synthetic pet state completely unchanged");
Console.WriteLine($"Native pet appearance projection: {checks} assertions passed; pure original resources/Mode0/Mode1/N13 only, no actual client.");
