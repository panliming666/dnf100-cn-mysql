using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using FreshRoot;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
// Deliberately no constructor and no database connection: a call that
// reaches the native persistence lock throws before any commit can occur.
var store=(CharStore)RuntimeHelpers.GetUninitializedObject(typeof(CharStore));
var type=typeof(CharStore);
var gate=type.GetField("_gate",BindingFlags.Instance|BindingFlags.NonPublic)!;
if(store.PostgresUp || gate.GetValue(store)!=null)
    throw new InvalidOperationException("Refusing to run without the deliberately uninitialized persistence boundary.");
var use=type.GetMethod("UseBagConsumable",BindingFlags.Instance|BindingFlags.NonPublic)!;
var policy=type.Assembly.GetType("FreshRoot.RegularPotions")!.GetMethod("RequiresSeparateAction",BindingFlags.Static|BindingFlags.NonPublic)!;
int checks=0,failures=0;
void Check(bool ok,string label)
{
    checks++;
    if(!ok)failures++;
    Console.WriteLine((ok?"PASS ":"FAIL ")+label);
}
bool ReachesPersistence(CharRow row,ushort slot,long id,Dictionary<int,long> timers,out bool rejected)
{
    rejected=false;
    try {rejected=use.Invoke(store,[row,slot,id,timers])==null;return false;}
    catch(TargetInvocationException e) when(e.InnerException is ArgumentNullException inner &&
        inner.StackTrace?.Contains("FreshRoot.CharStore.CommitCharacterState",StringComparison.Ordinal)==true &&
        inner.StackTrace.Contains("FreshRoot.CharStore.RemoveBagItems",StringComparison.Ordinal)) {return true;}
}
CharRow Fixture(long item,ushort slot,int count)=>new(1,"synthetic",0,"synthetic",100,0,
    $"{{\"level\":100,\"inventory\":[[{slot},{item},{count}]]}}");
foreach(long id in new long[]{2600014,490701707,2749064,2680443,2680728,2680784})
{
    Check(policy.Invoke(null,[id]) is true,$"瞬移药{id}必须专用动作");
    foreach(ushort slot in new ushort[]{3,65})
    foreach(int count in new[]{1,2})
    {
        var row=Fixture(id,slot,count);
        string before=row.StateJson;
        var timers=new Dictionary<int,long>{{123,456}};
        bool attempted=ReachesPersistence(row,slot,id,timers,out bool rejected);
        Check(!attempted && rejected,$"瞬移药{id} slot={slot} count={count} 通用消费在提交前拒绝");
        Check(row.StateJson==before && CharStore.GetInventory(row).Single().Count==count &&
            timers.Count==1 && timers[123]==456,$"瞬移药{id} slot={slot} count={count} 原状态和冷却不变");
    }
}
var ordinary=Fixture(8,65,2);
Check(policy.Invoke(null,[8L]) is false && ReachesPersistence(ordinary,65,8,new(),out _),
    "普通恢复药仍走原有消费提交路径");
Console.WriteLine($"{checks-failures}/{checks} 项，{failures} 失败；仅合成数据+无数据库持久化边界验证");
return failures==0?0:1;
