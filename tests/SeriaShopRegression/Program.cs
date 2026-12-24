using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

int assertions = 0;
void Check(bool ok, string name)
{
    if (!ok) throw new InvalidOperationException("FAIL " + name);
    assertions++;
    Console.WriteLine("PASS " + name);
}

CharRow Row(int gold = 100000, (int Slot,long Id,long Count)[]? bag = null, params int[] locked)
{
    var root = new JsonObject { ["gold"] = gold };
    root["inventory"] = JsonSerializer.SerializeToNode((bag ?? []).Select(i => new long[]{i.Slot,i.Id,i.Count}));
    if (locked.Length != 0)
        root["inventory_locks"] = new JsonObject(locked.Select(i =>
            KeyValuePair.Create<string,JsonNode?>(i.ToString(),JsonValue.Create(true))));
    return new CharRow(1,"seria-synthetic",0,"赛丽亚商店回归",100,0,root.ToJsonString());
}
long Held(CharRow row,long id) => CharStore.GetInventory(row).Where(i=>i.ItemId==id).Sum(i=>i.Count);

long[] flowers = [2680313,2680314,2680328,2680329];
long[] colors = [3033,3034,3035,3036];
long[] potions = [1106,1107,1108,1112,1113,1114];
long[] potionPrices = [100,200,400,100,200,400];

Check(EquipmentMetadata.WornSlot(400330062)==17 && EquipmentMetadata.SellPrice(400330062)==1 &&
      !AccountCargoPolicy.Allows(400330062,false),"native title keeps its equipment type, sale price and binding");
Check(colors.All(id=>AccountCargoPolicy.Allows(id,false)) &&
      AccountCargoPolicy.Allows(3037,false) && potions.All(id=>AccountCargoPolicy.Allows(id,false)) &&
      flowers.All(id=>AccountCargoPolicy.Allows(id,false)),"PVF-derived binding applies to original coupons and materials");
Check(flowers.All(id=>CharStore.CategoryRange(id)==(121,176)),"four shop gifts are native material-tab items");

var offerMethod=typeof(CharStore).GetMethod("SeriaShopOffered",BindingFlags.NonPublic|BindingFlags.Static)
    ?? throw new InvalidOperationException("FAIL ordinary Seria shop offer list absent");
bool Offered(uint id)=>(bool)offerMethod.Invoke(null,[id])!;
Check(colors.Concat(potions).Concat(flowers).Append(400330062L).All(id=>Offered((uint)id)) &&
      !Offered(10149519) && !Offered(490709560) && !Offered(490711078) && !Offered(123),
      "only 15 documented regular offers are accepted");
var planMethod=typeof(CharStore).GetMethod("PlanSeriaShopPurchase",BindingFlags.NonPublic|BindingFlags.Static)
    ?? throw new InvalidOperationException("FAIL ordinary Seria shop purchase planner absent");
CharStore.NpcBuyResult? Plan(CharRow row,uint item,uint count)
{
    string original=row.StateJson;
    var result=(CharStore.NpcBuyResult?)planMethod.Invoke(null,[row,item,count]);
    if(row.StateJson!=original)throw new InvalidOperationException("FAIL input snapshot changed");
    return result;
}
var roomMethod=typeof(CharStore).GetMethod("SeriaShopRoom",BindingFlags.NonPublic|BindingFlags.Static)
    ?? throw new InvalidOperationException("FAIL Seria shop location guard absent");
bool Room(uint town,uint area,int run,uint party,bool raid) =>
    (bool)roomMethod.Invoke(null,[town,area,run,party,raid])!;
Check(Room(38,1,0,0,false) && !Room(38,0,0,0,false) && !Room(39,1,0,0,false) &&
    !Room(38,1,8,0,false) && !Room(38,1,0,1,false) && !Room(38,1,0,0,true),
    "shop is confined to the ordinary Seria room");

foreach(var item in colors)
{
    var start=Row(bag:[(367,3037,15),(CharStore.FixedCubeSlot(item),item,2)]);
    var next=Plan(start,(uint)item,3);
    Check(next!=null && next.Slot==CharStore.FixedCubeSlot(item) && next.Count==5 &&
          Held(next.Row,3037)==0 && Held(next.Row,item)==5 &&
          CharStore.GetGold(next.Row)==CharStore.GetGold(start) &&
          !CharStore.GetInventory(next.Row).Any(i=>i.Slot==367),
          $"color {item} exact 5:1 batch consumes zero-count row and keeps fixed slot");
}
var cube=Row(bag:[(367,3037,11),(363,3033,2)]);
var first=Plan(cube,3033,1)!;
var second=Plan(first.Row,3033,1)!;
Check(Held(first.Row,3037)==6 && Held(second.Row,3037)==1 && Held(second.Row,3033)==4 &&
      Plan(second.Row,3033,1)==null,"legitimate repeat spends another real price without insufficient balance");
Check(Plan(Row(bag:[(367,3037,4)]),3033,1)==null,"insufficient cubes refused");
Check(Plan(Row(bag:[(121,3037,5)]),3033,1)==null,"source must occupy the native cube slot, not a forged material position");
Check(Plan(Row(bag:[(367,3037,5)]) with {Level=0},3033,1)==null,"invalid character level refused");
Check(Plan(Row(bag:[(367,3037,5)],locked:[367]),3033,1)==null,"locked source refused");
Check(Plan(Row(bag:[(367,3037,5),(363,3033,1)],locked:[363]),3033,1)==null,"locked occupied fixed target refused");
Check(Plan(Row(bag:[(367,3037,5)],locked:[363]),3033,1)==null,"locked empty fixed target refused");
Check(Plan(Row(bag:[(367,3037,5),(363,3033,int.MaxValue)]),3033,1)==null,"fixed cube stack overflow refused");
Check(Plan(Row(bag:[(367,3037,327675)]),3036,65535) is {Count:65535},"maximum valid wire quantity accepted where capacity permits");

for(int i=0;i<potions.Length;i++)
{
    uint item=(uint)potions[i];int price=(int)potionPrices[i];
    var start=Row(gold:price*3,bag:[(65,item,1)]);
    var next=Plan(start,item,3);
    Check(next is {Slot:65,Count:4} && Held(next.Row,item)==4 && CharStore.GetGold(next.Row)==0,
        $"potion {item} charges verified native gold price per unit");
    Check(Plan(Row(gold:price-1),item,1)==null,$"potion {item} rejects insufficient gold");
}

foreach(uint item in flowers.Select(x=>(uint)x))
{
    var start=Row(gold:100000,bag:[(121,item,999)]);
    var next=Plan(start,item,2);
    Check(next is {Slot:122,Count:2} && Held(next.Row,item)==1001 && CharStore.GetGold(next.Row)==99800,
        $"material {item} uses another legal slot instead of overflowing 1000");
    Check(Plan(Row(gold:100000),item,1000) is {Slot:121,Count:1000},$"material {item} exact single-stack limit");
    Check(Plan(Row(gold:200000),item,1001)==null,$"material {item} rejects quantity above native stack limit");
}
var full=Enumerable.Range(121,32).Select(i=>(i,2680313L,1000L)).ToArray();
Check(Plan(Row(gold:100000,bag:full),2680313,1)==null,"full material tab refuses the entire purchase");
var lockedMaterial=Plan(Row(gold:200,bag:[(121,2680313,1)],locked:[121]),2680313,2);
Check(lockedMaterial is {Slot:122,Count:2} && Held(lockedMaterial.Row,2680313)==3,
    "material purchase preserves locked stack and uses another unlocked slot");
var fullPotion=Enumerable.Range(65,32).Concat(Enumerable.Range(3,6)).Select(i=>(i,1107L,(long)int.MaxValue)).ToArray();
Check(Plan(Row(gold:100000,bag:fullPotion),1107,1)==null,"full potion tab rejects payment");
var title=Plan(Row(gold:1),400330062,1);
Check(title is {Slot:9,Count:1} && CharStore.GetGold(title.Row)==0,"single title purchases into native equipment tab");
Check(Plan(Row(gold:100),400330062,2)==null,"title multi-purchase refused");
Check(Plan(Row(gold:0),400330062,1)==null,"title payment must exist");
var fullGear=Enumerable.Range(9,32).Select(i=>(i,400330062L,1L)).ToArray();
Check(Plan(Row(gold:100,bag:fullGear),400330062,1)==null,"full equipment tab refuses title payment");
Check(Plan(Row(gold:100000),1106,0)==null &&
      Plan(Row(gold:int.MaxValue),1106,65536)==null &&
      Plan(Row(gold:int.MaxValue),1114,uint.MaxValue)==null,"zero, wire overflow and uint overflow refused");
Check(Plan(Row(gold:int.MaxValue,bag:[(367,3037,int.MaxValue)]),3033,uint.MaxValue)==null,"cube quantity overflow refused");
Check(Plan(Row(gold:100000),10149519,1)==null && Plan(Row(gold:100000),490709560,1)==null &&
      Plan(Row(gold:100000),123,1)==null,"old unavailable goods and unknown goods never consume payment");
var danjinPrice=typeof(CharStore).GetMethod("SeriaDanjinPrice",BindingFlags.NonPublic|BindingFlags.Static)!;
Check(Plan(Row(gold:100000),490711078,1)==null && Plan(Row(gold:100000),490711079,1)==null &&
      Plan(Row(gold:100000),490711080,1)==null &&
      (long)danjinPrice.Invoke(null,[490711078u])! == 490708133 &&
      (long)danjinPrice.Invoke(null,[490711079u])! == 490708134 &&
      (long)danjinPrice.Invoke(null,[490711080u])! == 490708135,
      "Danjin boxes stay on the separate existing event route with unchanged prices");
Console.WriteLine($"Seria shop contract: {assertions} assertions passed.");

if (args.Contains("--mysql")) MySqlPurchaseAudit.Run();
