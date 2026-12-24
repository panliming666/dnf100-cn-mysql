using System.Reflection;
using System.Collections;
using FreshRoot;

const BindingFlags stat=BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
const BindingFlags ctor=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
const long coin=490985050;
const int stack=65535;
const long gear=100070686;
int assertions=0;
void Check(bool valid,string name)
{
    if(!valid)throw new InvalidOperationException(name);
    assertions++;
}
var asm=typeof(CharStore).Assembly;
var synthetic=Path.Combine(Path.GetTempPath(),"cn100-gm-batch-"+Guid.NewGuid().ToString("N"));
asm.GetType("FreshRoot.SoloLogin")!.GetMethod("ConfigureRemoteClientDirectory",stat)!.Invoke(null,[synthetic]);
var mod=asm.GetType("FreshRoot.ModCatalog")!.GetProperty("Data",stat)!.GetValue(null)!;
var caps=(Dictionary<long,int>)mod.GetType().GetProperty("StackLimits")!.GetValue(mod)!;
caps.Add(coin,stack);
var row1=new CharRow(1,"synthetic-gm-batch",0,"First",40,0,"{}");
var row2=new CharRow(2,"synthetic-gm-batch",1,"Second",40,0,"{}");
var chunk=typeof(CharStore).GetMethod("GmMailChunk",stat)!;
var place=typeof(CharStore).GetMethod("PlaceInBag",stat)!;
var created=typeof(CharStore).GetMethod("GetCreated",stat)!;
var editable=typeof(CharStore).GetMethod("EditableGear",stat)!;
var preflight=typeof(GameServer).GetMethod("PreflightDelivery",stat);
var bag=new List<(int Slot,long ItemId,long Count)>();
Check((long)chunk.Invoke(null,[row1,coin])! == stack,"authority returns the original stack limit");
Check(!(bool)place.Invoke(null,[row1,bag,coin,88888L,null,true,false,false,0L])!&&bag.Count==0,
    "a legacy single 88888-coin attachment cannot fit even an empty bag");
if(args.Contains("--expect-baseline"))
{
    Check(preflight==null,"baseline has no common batch preflight");
    Console.WriteLine($"GM_BATCH_BASELINE_REPRO {assertions} assertions");return;
}
Check(preflight!=null,"current assembly contains the production batch planner");
var rt=typeof(GameServer).GetNestedType("GmRecipient",BindingFlags.NonPublic)!;
var pt=typeof(GameServer).GetNestedType("GmDelivery",BindingFlags.NonPublic)!;
var rc=rt.GetConstructors(ctor).Single(c=>c.GetParameters().Length==4);
var pc=pt.GetConstructors(ctor).Single(c=>c.GetParameters().Length==11);
var recipients=Array.CreateInstance(rt,2);
long Created(CharRow r)=>Convert.ToInt64(created.Invoke(null,[r]));
recipients.SetValue(rc.Invoke([row1.Id,row1.AccountId,row1.Name,Created(row1)]),0);
recipients.SetValue(rc.Invoke([row2.Id,row2.AccountId,row2.Name,Created(row2)]),1);
object Plan(long item,int quantity,Dictionary<int,ulong> sent)=>pc.Invoke(
    [Guid.NewGuid().ToString("N"),row1.Id,0L,item,quantity,0,"Synthetic",0,0,recipients,sent]);
CharRow? Find(int id)=>id==row1.Id?row1:id==row2.Id?row2:null;
int[] Pending(object plan,int? only,Func<int,CharRow?> finder)=>
    ((IEnumerable)preflight!.Invoke(null,[plan,only,finder])!).Cast<object>()
        .Select(r=>(int)r.GetType().GetProperty("Id")!.GetValue(r)!).ToArray();
bool Refuses(object plan,int? only,Func<int,CharRow?> finder,string text)
{
    try{Pending(plan,only,finder);return false;}
    catch(TargetInvocationException e) when(e.InnerException is InvalidDataException why)
    {return why.Message.Contains(text,StringComparison.Ordinal);}
}
var empty=new Dictionary<int,ulong>();
Check(Pending(Plan(coin,stack,empty),null,Find).SequenceEqual(new[]{1,2})&&empty.Count==0,
    "actual maximum passes for both recipients without altering receipts");
Check(Refuses(Plan(coin,stack+1,empty),null,Find,"分批")&&empty.Count==0,
    "whole new batch refuses one above cap before returning any planned delivery");
Check(Refuses(Plan(coin,88888,empty),2,Find,"分批")&&empty.Count==0,
    "targeted send cannot create an oversized attachment");
Check(Refuses(Plan(coin,stack,empty),null,id=>id==2?row2 with {AccountId="another-account"}:row1,"收件人")&&empty.Count==0,
    "second invalid recipient cancels preflight of both before delivery");
Check(Refuses(Plan(coin,stack,empty),1,id=>id==2?null:row1,"收件人")&&empty.Count==0,
    "targeted first recipient cannot bypass validation of other pending recipients");
Check((bool)editable.Invoke(null,[gear])!,"fixture is actual editable equipment");
Check(Pending(Plan(gear,1,empty),null,Find).Length==2&&Refuses(Plan(gear,2,empty),null,Find,"分批"),
    "equipment remains one item per recipient");
var oldSent=new Dictionary<int,ulong>{{1,9001}};
var old=Plan(coin,88888,oldSent);
int lookups=0;
CharRow? CountingFind(int id){lookups++;return Find(id);}
Check(Pending(old,1,CountingFind).Length==0&&lookups==0&&oldSent.Count==1&&oldSent[1]==9001,
    "already-delivered old oversized target replays without revalidating quantity");
Check(Refuses(old,2,CountingFind,"分批")&&oldSent.Count==1&&oldSent[1]==9001,
    "old unsent oversized target refuses without changing the already-delivered receipt");
var allSent=new Dictionary<int,ulong>{{1,9001},{2,9002}};
Check(Pending(Plan(coin,88888,allSent),null,_=>throw new InvalidOperationException()).Length==0&&allSent.Count==2,
    "a completed old oversized batch replays without reading recipient state");
Check(Pending(Plan(coin,stack,oldSent),null,Find).SequenceEqual(new[]{2})&&oldSent.Count==1,
    "valid partially completed batch plans only the remaining recipient");
Console.WriteLine($"GM_BATCH_DELIVERY_REGRESSION_PASS {assertions} assertions");
