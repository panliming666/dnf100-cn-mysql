using System.Buffers.Binary;
using FreshRoot;

// Read-only native bead table and equipment-card projection. No actual
// application, item grant/consumption, transaction, client or database.
const long firstTitle=400330435,secondTitle=400330436,otherTitle=400330062,weapon=101030782;
int checks=0;
void Check(bool valid,string label)
{
    if(!valid)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
Check(EquipmentMetadata.WornSlot(firstTitle)==17&&EquipmentMetadata.WornSlot(secondTitle)==17&&
    EquipmentMetadata.WornSlot(otherTitle)==17&&EquipmentMetadata.WornSlot(weapon)==11&&
    CharStore.ActorSlotForEquipSlot(17)==13&&CharStore.ActorSlotForEquipSlot(11)==12&&
    WeaponCraftCN.AllowEnchant(firstTitle)&&WeaponCraftCN.AllowEnchant(secondTitle)&&WeaponCraftCN.AllowEnchant(weapon),
    "actual current title/weapon source parts, canonical actor mapping and existing enchant eligibility");
var forest=Enumerable.Range(490710745,63).Select(id=>(Bead:(long)id,Card:(uint)(490706080+id-490710745)))
    .Concat(new (long Bead,uint Card)[]{(490710840,490710842),(490710841,490710843)}).ToArray();
Check(forest.Length==65&&forest.Select(r=>r.Bead).Distinct().Count()==65&&forest.Select(r=>r.Card).Distinct().Count()==65,
    "original exact 65 World Tree title bead identifiers");
foreach(var (id,card) in forest)
{
    var rule=DirectBeads.Find(id);
    Check(DirectBeads.Active(id)&&rule is {Parts:131072,MinRarity:0,CoolTime:0}&&rule.Card==card&&
        DirectBeads.TargetAllowed(id,firstTitle)&&DirectBeads.TargetAllowed(id,secondTitle)&&
        !DirectBeads.TargetAllowed(id,otherTitle)&&!DirectBeads.TargetAllowed(id,weapon)&&ModCatalog.ShowCard(card),
        "actual original specific-title bead mapping and explicit allowed targets "+id);
}
(long Id,uint Card,int Mask)[] palace=[
    (490023375,490023374,2048),
    (490023379,490023376,40960),
    (490023380,490023377,43008),
    (490023381,490023378,86016),
    (490023383,490023382,86016),
    (490023385,490023384,524288),
    (490023387,490023386,524288),
    (490023389,490023388,262144),
    (490023391,490023390,262144),
    (490023393,490023392,14680064),
    (490023397,490023396,14680064),
    (490023399,490023398,1048576)
];
foreach(var (id,card,mask) in palace)
{
    var rule=DirectBeads.Find(id);
    Check(DirectBeads.Active(id)&&rule is {MinRarity:0,CoolTime:10000}&&rule.Card==card&&rule.Parts==mask&&
        (card==490023374?!EnchantCards.Items.ContainsKey(card):
         EnchantCards.Items.TryGetValue(card,out var original)&&original.Slots==mask)&&ModCatalog.ShowCard(card),
        "actual original Palace bead/card mapping, native mask and 10-second rule "+id);
}
var weaponRule=DirectBeads.Find(490023375)!;
Check(DirectBeads.TargetAllowed(490023375,weapon)&&(weaponRule.Parts&(1<<EquipmentMetadata.WornSlot(weapon)))!=0&&
    (weaponRule.Parts&(1<<EquipmentMetadata.WornSlot(firstTitle)))==0,
    "original Palace weapon-only bead fits the actual weapon part but not title");
const int bagTitleSlot=9,bagWeaponSlot=10,titleWornKey=65536+17,weaponWornKey=65536+11;
var craft=new Dictionary<int,CharStore.CraftState>{
    [bagTitleSlot]=new(firstTitle,EnchantCard:490706080,EnchantStage:0),
    [bagWeaponSlot]=new(weapon,EnchantCard:490023374,EnchantStage:0),
    [titleWornKey]=new(secondTitle,EnchantCard:490710843,EnchantStage:0),
    [weaponWornKey]=new(weapon,EnchantCard:490023374,EnchantStage:0)
};
var abilities=new Dictionary<int,CharStore.ChangeAbilityState>();
uint U32(byte[] bytes,int offset)=>BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
void Row(byte[] baseline,int key,long item,uint card,string label)
{
    byte[] output=(byte[])baseline.Clone();
    Packets.ApplyCraftAttributes(output,3,key,craft,abilities);
    Check(baseline.Length==156&&U32(baseline,5)==item&&U32(baseline,17)==0&&
        U32(output,17)==card&&output[21]==0&&
        output.AsSpan(0,17).SequenceEqual(baseline.AsSpan(0,17))&&
        output.AsSpan(22).SequenceEqual(baseline.AsSpan(22)),
        label+" actual native N14 card@14/stage@18 within 153B row, all unrelated bytes untouched");
}
Row(Packets.UpdateItem14(bagTitleSlot,firstTitle,1),bagTitleSlot,firstTitle,490706080,"bag title with original first bead");
Row(Packets.UpdateItem14(bagWeaponSlot,weapon,1,null,new Dictionary<int,int>{{bagWeaponSlot,20}}),
    bagWeaponSlot,weapon,490023374,"bag weapon original weapon-only card");
Row(Packets.WornUpdate14(13,17,secondTitle),titleWornKey,secondTitle,490710843,"worn title original last bead");
Row(Packets.WornUpdate14(12,11,weapon,null,new Dictionary<int,int>{{weaponWornKey,20}}),
    weaponWornKey,weapon,490023374,"worn weapon original independent card");
var different=Packets.UpdateItem14(bagTitleSlot,otherTitle,1);
var wrongKey=(byte[])different.Clone();
Packets.ApplyCraftAttributes(wrongKey,3,bagTitleSlot,craft,abilities);
Check(wrongKey.SequenceEqual(different),"saved title enchant does not leak onto a different native title in reused bag slot");
var actor=Packets.WornUpdate14(13,17,firstTitle);
var wrongActor=(byte[])actor.Clone();
Packets.ApplyCraftAttributes(wrongActor,3,titleWornKey,craft,abilities);
Check(wrongActor.SequenceEqual(actor),"saved specific title card does not leak onto another template in same actor slot");
Console.WriteLine($"Native direct bead reading: {checks} assertions passed; pure existing rule and card projection only, no enchant application.");
