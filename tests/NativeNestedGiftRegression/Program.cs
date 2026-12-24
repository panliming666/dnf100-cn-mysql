using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
const long FillerGear=100312095, FillerConsumable=8;
const ushort Slot=65;
const long Now=1700000000;
int checks=0, failures=0;
void Check(bool ok,string name)
{
    checks++;
    if(!ok) failures++;
    Console.WriteLine((ok?"PASS ":"FAIL ")+name);
}
CharRow Fixture(long source,long quantity,long child=0,long childCount=0,
    bool fullGear=true,bool fullConsumables=false,bool locked=false)
{
    var items=new List<long[]>{new long[]{Slot,source,quantity}};
    if(fullGear)
        for(int i=9;i<=40;i++)items.Add(new long[]{i,FillerGear,1});
    if(child>0)items.Add(new long[]{66,child,childCount});
    if(fullConsumables)
    {
        for(int i=3;i<=8;i++)items.Add(new long[]{i,FillerConsumable,1});
        for(int i=66;i<=96;i++)
            if(child==0 || i!=66)items.Add(new long[]{i,FillerConsumable,1});
    }
    var root=new JsonObject {["inventory"]=JsonSerializer.SerializeToNode(items)};
    if(locked)root["inventory_locks"]=new JsonObject{[Slot.ToString()]=true};
    return new CharRow(1,"synthetic",0,"synthetic",100,0,root.ToJsonString());
}
byte[] Selection(long id,byte category=0)
{
    var body=new byte[14];
    BitConverter.GetBytes(Slot).CopyTo(body,0);
    BitConverter.GetBytes(1u).CopyTo(body,2);
    body[6]=category;
    BitConverter.GetBytes(checked((uint)id)).CopyTo(body,8);
    return body;
}
GiftCatalog.Plan Build(CharRow row,long id,byte category=0)=>
    GiftCatalog.Build(row,Selection(id,category),160,Now,0);
bool Rejects(CharRow row,long id,byte category,string? message=null)
{
    string state=row.StateJson;
    try { Build(row,id,category);return false; }
    catch(InvalidDataException e)
    {
        return row.StateJson==state && (message==null || e.Message==message);
    }
}
long Capacity(long id)
{
    var method=typeof(CharStore).GetMethods(BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic)
        .Single(m=>m.Name=="StackCapacity"&&m.GetParameters().Length==1);
    return Convert.ToInt64(method.Invoke(null,[Convert.ChangeType(id,method.GetParameters()[0].ParameterType)]));
}
var pairs = new (long Source,long Child,byte Category)[]
{
    (10304847,10304375,0),(10304847,10304376,0),
    (10304848,10304375,0),(10304848,10304376,0),
    (10155152,10155197,0),(10155152,10155198,1)
};
foreach(var (source,child,category) in pairs)
{
    Check(GiftCatalog.Contains(source)&&GiftCatalog.Contains(child)&&
        CharStore.CategoryRange(child).Start==65,$"{source}->{child} 原生子盒使用消耗品页");
    var row=Fixture(source,2);
    string before=row.StateJson;
    var plan=Build(row,child,category);
    Check(plan.Source==source&&plan.OpenCount==1&&plan.Rewards.Count==1&&
        plan.Rewards[0] is {Kind:"stackable",Count:1}&&plan.Rewards[0].Item==child,
        $"{source}->{child} 保留原生候选、数量和STK类型");
    Check(plan.Inventory.Single(i=>i.Slot==Slot).Count==1&&
        plan.Inventory.Single(i=>i.ItemId==child).Slot==66&&
        plan.Inventory.Count(i=>i.Slot is >=9 and <=40)==32,
        $"{source}->{child} 装备页满时仍放入合法消耗品格");
    var preview=CharStore.PreviewGift(row,plan);
    Check(CharStore.GetInventory(preview).OrderBy(i=>i.Slot).SequenceEqual(plan.Inventory.OrderBy(i=>i.Slot))&&
        row.StateJson==before,$"{source}->{child} 预览完整且未写入原角色");
    var cap=Capacity(child);
    Check(cap>1&&!CharStore.SeparateCopies(child),$"{child} 原生可堆叠容量");
    if(cap>1 && !CharStore.SeparateCopies(child))
    {
        var almost=Fixture(source,2,child,cap-1,fullConsumables:true);
        var merge=Build(almost,child,category);
        Check(merge.Inventory.Single(i=>i.ItemId==child).Count==cap&&
            merge.Inventory.Single(i=>i.ItemId==source).Count==1,
            $"{source}->{child} 满页可合并至原生堆叠上限");
        var full=Fixture(source,2,child,cap,fullConsumables:true);
        Check(Rejects(full,child,category,"Gift cannot fit in unlocked inventory slots")&&
            CharStore.GetInventory(full).Single(i=>i.ItemId==source).Count==2,
            $"{source}->{child} 无合法空位且堆叠已满时保留原盒");
    }
    var locked=Fixture(source,2,locked:true);
    Check(CharStore.LockedInBag(locked,Slot)&&Rejects(locked,child,category,"礼盒所在格已锁定。"),
        $"{source}->{child} 锁定礼盒仍拒绝");
    Check(Rejects(row,source,category),$"{source}->{child} 非候选仍拒绝");
}
Check(Rejects(Fixture(10155152,1),10155198,0)&&Rejects(Fixture(10155152,1),10155197,1),
    "不能跨类别领取另一份子盒");
var known=Build(Fixture(10312673,2),10313658);
Check(known.Rewards.Single().Kind=="stackable"&&known.Inventory.Single(i=>i.ItemId==10313658).Slot==66,
    "既有冒险团子盒分类行为不变");
var gear=Build(Fixture(10304375,1,fullGear:false),100312095);
Check(gear.Rewards.Single().Kind=="equipment"&&gear.Inventory.Single(i=>i.ItemId==100312095).Slot==9,
    "真正的装备候选仍发到装备格");
Check(Rejects(Fixture(10304375,1),100312095,0,"Gift cannot fit in unlocked inventory slots"),
    "真正的装备候选不能绕过装备页容量");
Console.WriteLine($"{checks-failures}/{checks} 项，{failures} 失败；真实生产开盒计划和预览，无数据库");
return failures==0?0:1;
