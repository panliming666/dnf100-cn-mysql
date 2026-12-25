using System.Buffers.Binary;
using FreshRoot;

// Native resource and encoder oracle only. No adjustment transaction,
// item consumption, database, actual game character or client operation.
const long weapon=101030782,shoulder=400180181;
const long weaponBox=2683895,armorBox=2683896,silverBox=490710318;
const int bagSlot=9,secondBagSlot=10,wornSlot=11,actorSlot=12,wornKey=65536+wornSlot;
int checks=0;
void Check(bool yes,string name)
{
    if(!yes)throw new InvalidOperationException("FAIL "+name);
    checks++;Console.WriteLine("PASS "+name);
}
var row=new CharRow(1,"synthetic_native_quality",0,"品级审",100,0,CharStore.NewState(0,100,0));
Check(EquipmentAdjustments.Part(weapon)=="[weapon]"&&EquipmentAdjustments.Part(shoulder)=="[shoulder]"&&
    CharStore.WornSlotForEquipment(weapon)==wornSlot&&CharStore.ActorSlotForEquipSlot(wornSlot)==actorSlot&&
    CharStore.CategoryRange(weapon).Start==9&&RepairCatalog.MaxDurability((int)weapon)==45,
    "actual native weapon/shoulder metadata and source canonical actor mapping");
Check(EquipmentAdjustments.Data.Value.Quality[weaponBox] is {MinimumPercent:100,MaximumPercent:100,Kind:1}&&
    EquipmentAdjustments.Data.Value.Quality[armorBox] is {MinimumPercent:100,MaximumPercent:100,Kind:1}&&
    EquipmentAdjustments.Data.Value.Quality[silverBox] is {MinimumPercent:80,MaximumPercent:99,Kind:2}&&
    EquipmentAdjustments.Allowed(row,weaponBox,weapon)&&!EquipmentAdjustments.Allowed(row,weaponBox,shoulder)&&
    EquipmentAdjustments.Allowed(row,armorBox,shoulder)&&!EquipmentAdjustments.Allowed(row,armorBox,weapon)&&
    EquipmentAdjustments.Allowed(row,silverBox,weapon),
    "actual weapon-only and armor-only 100 percent rules and original silver 80..99 range");
byte[] Bag(int slot)=>Packets.UpdateItem14(slot,weapon,1,null,new Dictionary<int,int>{{slot,20}});
byte[] Worn()=>Packets.WornUpdate14(actorSlot,wornSlot,weapon,null,new Dictionary<int,int>{{wornKey,20}});
var abilities=new Dictionary<int,CharStore.ChangeAbilityState>();
byte[] Overlay(byte[] original,int key,Dictionary<int,CharStore.CraftState> states)
{
    var copy=(byte[])original.Clone();
    Packets.ApplyCraftAttributes(copy,3,key,states,abilities);
    return copy;
}
uint Quality(byte[] frame)=>BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(9));
bool SameOutsideQuality(byte[] original,byte[] projected)=>
    original.Length==projected.Length&&original.AsSpan(0,9).SequenceEqual(projected.AsSpan(0,9))&&
    original.AsSpan(13).SequenceEqual(projected.AsSpan(13));
var first=Bag(bagSlot);var second=Bag(secondBagSlot);var worn=Worn();
Check(first.Length==156&&second.Length==156&&worn.Length==156&&
    first[0]==0&&worn[0]==3&&BinaryPrimitives.ReadUInt16LittleEndian(first.AsSpan(3))==bagSlot&&
    BinaryPrimitives.ReadUInt16LittleEndian(second.AsSpan(3))==secondBagSlot&&
    BinaryPrimitives.ReadUInt16LittleEndian(worn.AsSpan(3))==actorSlot&&
    BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(5))==weapon&&
    BinaryPrimitives.ReadUInt32LittleEndian(worn.AsSpan(5))==weapon&&
    BinaryPrimitives.ReadUInt16LittleEndian(first.AsSpan(14))==20&&
    BinaryPrimitives.ReadUInt16LittleEndian(worn.AsSpan(14))==20&&
    Quality(first)==1&&Quality(worn)==1,
    "actual original N14 bag/worn 153-byte records before quality overlay and known durability20");
// Raw stored values are the exact original C81 encoding in
// CharStore.Adjustments.cs, not an invented grade number or a random draw.
var states=new Dictionary<int,CharStore.CraftState>{
    [bagSlot]=new(weapon,Quality:999999973),       // original 80 percent
    [secondBagSlot]=new(weapon,Quality:999999992), // original 99 percent
    [wornKey]=new(weapon,Quality:999999998)        // original 100 percent sentinel
};
var one=Overlay(first,bagSlot,states);
var two=Overlay(second,secondBagSlot,states);
var three=Overlay(worn,wornKey,states);
Check(Quality(one)==999999973&&SameOutsideQuality(first,one),
    "actual native first weapon bag row quality80, only the explicit U32 changes");
Check(Quality(two)==999999992&&SameOutsideQuality(second,two),
    "actual native second same-template bag weapon quality99 remains independently positioned");
Check(Quality(three)==999999998&&SameOutsideQuality(worn,three),
    "actual canonical worn weapon row quality100, durability and all other bytes unchanged");
Check(Quality(first)==1&&Quality(second)==1&&Quality(worn)==1&&states[bagSlot].Quality==999999973&&
    states[secondBagSlot].Quality==999999992&&states[wornKey].Quality==999999998,
    "read-only core projection keeps input records and original quality snapshots unchanged");
var stale=new Dictionary<int,CharStore.CraftState>{
    [bagSlot]=new(shoulder,Quality:999999998),[wornKey]=new(shoulder,Quality:999999973)
};
Check(Overlay(first,bagSlot,stale).SequenceEqual(first)&&Overlay(worn,wornKey,stale).SequenceEqual(worn),
    "wrong original template at the same position cannot project another item's grade");
Check(Overlay(first,bagSlot,new()).SequenceEqual(first)&&
    Overlay(first,bagSlot,new(){[bagSlot]=new(weapon)}).SequenceEqual(first)&&
    Overlay(worn,wornKey,new(){[actorSlot]=new(weapon,Quality:999999998)}).SequenceEqual(worn),
    "absent/zero quality and wrong noncanonical worn key preserve original default row");
Console.WriteLine($"Native equipment quality projection: {checks} assertions passed; pure original metadata and N14 row encoding, no adjustment action.");
