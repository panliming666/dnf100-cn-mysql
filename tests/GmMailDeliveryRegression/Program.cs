using System.Collections;
using System.Reflection;
using System.Text.Json;
using FreshRoot;

const long coin=490985050;
const int stack=65535;
const BindingFlags flags=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
var asm=typeof(CharStore).Assembly;
// Dedicated process only; an absent synthetic client path avoids loading any real MOD/PVF.
var fixtures=Path.Combine(Path.GetTempPath(),"cn100-gm-mail-"+Guid.NewGuid().ToString("N"));
asm.GetType("FreshRoot.SoloLogin")!.GetMethod("ConfigureRemoteClientDirectory",flags)!.Invoke(null,[fixtures]);
var mod=asm.GetType("FreshRoot.ModCatalog")!.GetProperty("Data",flags)!.GetValue(null)!;
var caps=(Dictionary<long,int>)mod.GetType().GetProperty("StackLimits")!.GetValue(mod)!;
caps.Add(coin,stack); // RuleCompiler's validated 典藏币 cap, synthetic in-memory fixture.
var row=new CharRow(1,"synthetic-mail-only",0,"Synthetic",17,0,"{}");
var panel=typeof(CharStore).GetMethod("PanelGifts",flags)!;
var place=typeof(CharStore).GetMethod("PlaceInBag",flags)!;
var chunk=typeof(CharStore).GetMethod("GmMailChunk",flags)!;
int assertions=0;
void Check(bool condition,string label)
{
    if(!condition)throw new InvalidOperationException(label);
    assertions++;
}
long Count(object gift)=>Convert.ToInt64(gift.GetType().GetProperty("Count")!.GetValue(gift));
long Id(object gift)=>Convert.ToInt64(gift.GetType().GetProperty("Id")!.GetValue(gift));
long[] Counts(object[] gifts)=>gifts.Select(Count).ToArray();
object[] Gifts(params (long Item,int Count)[] lines)
{
    var edit=JsonSerializer.SerializeToElement(new{items=lines.Select(x=>new{itemId=x.Item,count=x.Count,level=0,attribute=0,forge=0})});
    return ((IEnumerable)panel.Invoke(null,[row,"send",edit])!).Cast<object>().ToArray();
}
bool Fits(List<(int Slot,long ItemId,long Count)> bag,long id,long quantity)
    => (bool)place.Invoke(null,[row,bag,id,quantity,null,true,false,false,0L])!;
bool Rejects(params (long Item,int Count)[] lines)
{
    try { Gifts(lines);return false; }
    catch(TargetInvocationException e) when(e.InnerException is InvalidDataException error)
    { return error.Message.Contains("9 封邮件",StringComparison.Ordinal); }
}
Check((long)chunk.Invoke(null,[row,coin])! == stack,"original shared chunk agrees with compiler's coin stack cap");
var oversized=new List<(int Slot,long ItemId,long Count)>();
Check(!Fits(oversized,coin,88888)&&oversized.Count==0,"legacy oversized attachment cannot claim even in empty inventory");
var gifts=Gifts((coin,88888));
Check(Counts(gifts).SequenceEqual(new long[]{65535,23353}),"reported quantity is split into two count-conserving letters");
Check(gifts.All(g=>Id(g)==coin),"split keeps original item identity");
var bag=new List<(int Slot,long ItemId,long Count)>();
Check(gifts.All(g=>Fits(bag,Id(g),Count(g))),"each newly planned attachment fits actual normal inventory planner");
Check(bag.Count==2&&bag.Sum(i=>i.Count)==88888,"actual inventory planner retains all original coins");
Check(Counts(Gifts((coin,65535))).SequenceEqual(new long[]{65535}),"exact cap stays in one letter");
Check(Counts(Gifts((coin,65536))).SequenceEqual(new long[]{65535,1}),"one above cap becomes a second letter");
Check(Counts(Gifts((coin,9*stack))).SequenceEqual(Enumerable.Repeat((long)stack,9)),"nine full letters accepted");
Check(Rejects((coin,9*stack+1)),"a tenth letter is rejected before delivery");
var mixed=Gifts((coin,stack+1),(3300,2));
Check(mixed.Length==3&&Id(mixed[2])==3300&&Count(mixed[2])==2,"companion item and its original count remain intact");
Check(Rejects((coin,8*stack+1),(3300,2)),"existing nine-letter limit applies to the whole mixed request");
Console.WriteLine($"GM_MAIL_DELIVERY_REGRESSION_PASS {assertions} assertions");
