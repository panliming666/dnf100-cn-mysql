using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json.Nodes;
using FreshRoot;

int checks=0;
void Check(bool pass,string name)
{
    if (!pass) throw new InvalidOperationException("FAIL "+name);
    checks++;
    Console.WriteLine("PASS "+name);
}

var production=typeof(CharStore).Assembly.GetType("FreshRoot.RogerProduction",throwOnError:true)!;
const BindingFlags methods=BindingFlags.NonPublic|BindingFlags.Static;
var read=production.GetMethod("Read",methods)!;
var eligible=production.GetMethod("AtProduction",methods)!;
var planMethod=typeof(CharStore).GetMethod("PlanRogerProduct",methods)!;
object? Read(byte[] body)=>read.Invoke(null,[body]);
bool Eligible(uint town,uint area,bool owner=true,string phase="Town",bool dead=false,byte run=0,uint party=0,bool raid=false,CharRow? row=null)
    => (bool)eligible.Invoke(null,[row??Fixture(0),owner,phase,dead,run,party,raid,town,area])!;
byte[] Frame(uint recipe, ushort qty,byte mode=1,byte tail0=0,byte tail1=1)
{
    byte[] body=new byte[9];
    BinaryPrimitives.WriteUInt32LittleEndian(body,recipe);
    body[4]=mode; BinaryPrimitives.WriteUInt16LittleEndian(body.AsSpan(5),qty);
    body[7]=tail0; body[8]=tail1;
    return body;
}
object? Plan(CharRow row,uint recipe,ushort qty,uint town=40,uint area=0)
    => planMethod.Invoke(null,[row,town,area,recipe,qty,string.Empty]);
T Field<T>(object p,string field)=>(T)p.GetType().GetProperty(field)!.GetValue(p)!;
CharRow After(CharRow row,object p)=>row with { StateJson=Field<string>(p,"State") };
long Count(CharRow row,uint id)=>CharStore.GetInventory(row).Where(x=>x.ItemId==id).Sum(x=>x.Count);

CharRow Fixture(int gold,params (int Slot,long Item,long Count)[] entries)
{
    var root=new JsonObject
    {
        ["gold"]=gold,
        ["inventory"]=new JsonArray(entries.Select(e=>(JsonNode)new JsonArray(e.Slot,e.Item,e.Count)).ToArray()),
        ["equipment"]=new JsonArray(),
        ["marker"]=new JsonArray("keep",123)
    };
    return new CharRow(1,"synthetic-roger",0,"生产回归",100,0,root.ToJsonString());
}
CharRow Edit(CharRow row,Action<JsonObject> action)
{
    var root=JsonNode.Parse(row.StateJson)!.AsObject();action(root);
    return row with {StateJson=root.ToJsonString()};
}
CharRow Gent(CharRow row)=>Edit(row,r=>r["completed_quests"]=new JsonArray(3515));
(int Slot,uint Item,uint Quantity,(ushort Slot,uint Count)[] Debits)? Decode(object plan)
{
    byte[] ack=Field<byte[]>(plan,"Ack");
    int n=ack[1],at=2;
    if(ack[0]!=1 || ack.Length!=2+7*n+3+153) return null;
    var debits=new (ushort,uint)[n];
    for(int i=0;i<n;i++)
    {
        if(ack[at]!=0) return null;
        debits[i]=(BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(at+1)),
            BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(at+3)));
        at+=7;
    }
    if(!ack.AsSpan(at,3).SequenceEqual(new byte[]{0,1,0}))return null;
    at+=3;
    return (BinaryPrimitives.ReadUInt16LittleEndian(ack.AsSpan(at)),
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(at+2)),
        BinaryPrimitives.ReadUInt32LittleEndian(ack.AsSpan(at+6)),debits);
}

Check(Read(Frame(5057,1)) is {} one && Field<uint>(one,"Recipe")==5057 &&
    Field<ushort>(one,"Quantity")==1,"exact native single C25 mode1");
Check(Read(Frame(5102,65535)) is {} many && Field<ushort>(many,"Quantity")==65535,"full U16 production quantity");
Check(new[]{Frame(5057,0),Frame(5056,1),Frame(5057,1,0),Frame(5057,1,2),
    Frame(5057,1,1,1),Frame(5057,1,1,0,0),Frame(5057,1)[..8],Frame(5057,1).Append((byte)0).ToArray()}
    .All(b=>Read(b)==null),"malformed, unknown, zero, original mode0 and nonzero tail cannot enter production");
Check(Eligible(40,0) && Eligible(40,3) && !Eligible(40,1) && !Eligible(38,1),
      "only the existing Roger native town areas are admitted");
Check(!Eligible(40,0,owner:false) && !Eligible(40,0,phase:"Dungeon") &&
      !Eligible(40,0,dead:true) && !Eligible(40,0,run:1) && !Eligible(40,0,party:1) &&
      !Eligible(40,0,raid:true),"owner, ordinary town, alive and no special/raid run required");

// NPC59 occupies only Gent_Workshop; native access requires level63 and
// completed 3515, not the unrelated Melvin side quest 5928.
var gent=Gent(Fixture(100,(121,3030,3))) with {Level=63};
Check(Eligible(6,0,row:gent),"Melvin native Gent workshop admitted at exact access threshold");
Check(!Eligible(6,0,row:gent with {Level=62}) && !Eligible(6,0,row:Fixture(0)) &&
    !Eligible(6,0,row:Edit(gent,r=>r["completed_quests"]=new JsonArray(5928,3528))),
    "Melvin requires actual region level and quest, not unrelated side quests");
Check(Enumerable.Range(1,5).All(area=>!Eligible(6,(uint)area,row:gent)) &&
    !Eligible(9,0,row:gent),"other Gent phases and unrelated towns rejected");
Check(!Eligible(6,0,owner:false,row:gent) && !Eligible(6,0,phase:"Dungeon",row:gent) &&
    !Eligible(6,0,dead:true,row:gent) && !Eligible(6,0,run:1,row:gent) &&
    !Eligible(6,0,party:1,row:gent) && !Eligible(6,0,raid:true,row:gent),
    "Melvin retains ordinary town ownership and activity checks");
Check(Plan(gent with {Level=62},5057,1,6,0)==null &&
    Plan(Fixture(100,(121,3030,3)),5057,1,6,0)==null &&
    Enumerable.Range(1,5).All(area=>Plan(gent,5057,1,6,(uint)area)==null),
    "direct transaction planner also rejects ineligible Melvin access");

// Independent expected vectors from the current embedded product20 table.
var vectors=new List<(uint Recipe,uint Source,int Required,int Price,uint Output)>();
uint[] sources=[3030,3028,3142,3027,3151,3156];
uint[] outputs=[3134,3138,3143,3147,3152,3157];
int[] prices=[50,200,1000,1400];
for(int g=0;g<6;g++)
 for(int j=0;j<4;j++)
    vectors.Add(((uint)(5057+4*g+j),sources[g],1,prices[j],outputs[g]+(uint)j));
vectors.AddRange(new (uint,uint,int,int,uint)[]{(5081,3021,1,1000,3168),(5082,3022,1,1000,3169),
    (5083,3023,1,1000,3172),(5084,3020,1,1000,3173),(5085,3019,1,1000,3174),
    (5101,3228,10,1500,3241),(5102,3241,10,2500,3240)});
Check(vectors.Count==31,"31 exact recipe IDs");

 // Rust compatibility is established by the actual C# catalog methods,
 // not by assuming every embedded product20 material shares a stack rule.
var levelShops=typeof(CharStore).Assembly.GetType("FreshRoot.LevelShops",true)!;
var actualRecipe=levelShops.GetMethod("RogerProduct",methods)!;
var ids=new SortedSet<long>();
foreach(var vector in vectors)
{
    var rule=actualRecipe.Invoke(null,[vector.Recipe])
        ?? throw new InvalidOperationException("Missing actual recipe "+vector.Recipe);
    ids.Add(Convert.ToInt64(rule.GetType().GetProperty("Ingredient")!.GetValue(rule)));
    ids.Add(Convert.ToInt64(rule.GetType().GetProperty("Result")!.GetValue(rule)));
}
Check(ids.Count==43 && ids.SequenceEqual(vectors.SelectMany(v=>new long[]{v.Source,v.Output}).Distinct().OrderBy(id=>id)),
    "43 actual product20 input/output item IDs agree with independent fixture table");
var capacity=typeof(CharStore).GetMethod("StackCapacity",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public)!;
var separate=typeof(CharStore).GetMethod("SeparateCopies",methods)!;
var exceptions=new List<string>();
foreach(long id in ids)
{
    var range=CharStore.CategoryRange(id);
    long max=Convert.ToInt64(capacity.Invoke(null,[Convert.ChangeType(id,capacity.GetParameters()[0].ParameterType)]));
    bool independent=(bool)separate.Invoke(null,[id])!;
    string observed=$"item={id} range={range.Start}..{range.End} capacity={max} separate={independent}";
    Console.WriteLine("CATALOG "+observed);
    if(range.Start!=121 || max!=int.MaxValue || independent)exceptions.Add(observed);
}
Check(exceptions.Count==0,"all 43 actual material category/capacity/copy rules; exceptions: "+string.Join("; ",exceptions));

foreach(var v in vectors)
 foreach(ushort qty in new ushort[]{1,3})
 {
    int charge=qty*v.Price,need=qty*v.Required;
    var row=Fixture(charge+17,(121,v.Source,need+2));
    string old=row.StateJson;
    var result=Plan(row,v.Recipe,qty) ?? throw new InvalidOperationException($"recipe {v.Recipe}, qty {qty} unavailable");
    var next=After(row,result);
    var ack=Decode(result);
    Check(row.StateJson==old && CharStore.GetGold(next)==17 && Count(next,v.Source)==2 &&
      Count(next,v.Output)==qty && Field<long>(result,"GoldCost")==charge &&
      ack is {} a && a.Item==v.Output && a.Quantity==qty && a.Slot>=121 &&
      a.Debits.SequenceEqual(new (ushort,uint)[]{(121,(uint)need),(0,(uint)charge)}),
      $"recipe {v.Recipe} quantity {qty}: exact materials, gold, reward and C25 deltas");
    var gentRow=Gent(row) with {Level=63};
    var roger=Plan(gentRow,v.Recipe,qty)!;
    var melvin=Plan(gentRow,v.Recipe,qty,6,0);
    Check(melvin!=null && Field<string>(melvin,"State")==Field<string>(roger,"State") &&
        Field<byte[]>(melvin,"Ack").SequenceEqual(Field<byte[]>(roger,"Ack")),
        $"Melvin recipe {v.Recipe} quantity {qty}: identical transaction and C25 bytes");
 }

var split=Fixture(500,(121,3030,2),(122,3030,4),(123,3134,7),(124,3134,50));
split=Edit(split,r=>r["inventory_locks"]=new JsonObject {["124"]=true});
var merged=Plan(split,5057,5)!;
var mergedAfter=After(split,merged);var mergedAck=Decode(merged)!.Value;
Check(CharStore.GetGold(mergedAfter)==250 && Count(mergedAfter,3030)==1 &&
    CharStore.GetInventory(mergedAfter).Single(i=>i.Slot==123).Count==12 &&
    CharStore.GetInventory(mergedAfter).Single(i=>i.Slot==124).Count==50,
    "split material consumption and unlocked output stack merge");
Check(mergedAck.Slot==123 && mergedAck.Quantity==5 &&
    mergedAck.Debits.SequenceEqual(new (ushort,uint)[]{(121,2),(122,3),(0,250)}),
    "ACK product row sends new five rather than merged twelve");
Check(JsonNode.DeepEquals(JsonNode.Parse(split.StateJson)!["inventory_locks"],
    JsonNode.Parse(mergedAfter.StateJson)!["inventory_locks"]),"locked unrelated stack remains locked");

var oneLocked=Edit(split,r=>r["inventory_locks"]=new JsonObject{["121"]=true});
Check(Plan(oneLocked,5057,5)==null,"insufficient unlocked stacks do not debit anything");
Check(Plan(Fixture(49,(121,3030,1)),5057,1)==null &&
    Plan(Fixture(100,(121,3030,1)),5057,2)==null,"insufficient gold or material rejected");
Check(Plan(Fixture(100,(65,3030,1)),5057,1)==null,"legacy wrong material tab cannot authorize debit");
Check(Plan(Fixture(100,(121,3030,1),(121,3030,1)),5057,1)==null,"ambiguous bag source rejected");
Check(Plan(Fixture(100,(121,3030,1)),5057,1,40,1)==null &&
    Plan(Fixture(100,(121,3030,1)),5056,1)==null &&
    Plan(Fixture(100,(121,3030,1)),5057,0)==null,"wrong area, unknown recipe, zero batch rejected");

var allSlots=Enumerable.Range(121,32).Select(slot=>(Slot:slot,Item:slot==121?3030L:3028L,Count:slot==121?100L:1L)).ToArray();
var full=Fixture(200,allSlots);
Check(Plan(full,5057,1)==null,"full material bag with no merge target or freed slot rejects all");
var freed=Fixture(50,allSlots.Select(e=>e.Slot==121?(121,3030L,1L):e).ToArray());
var freedPlan=Plan(freed,5057,1)!;var freedAfter=After(freed,freedPlan);
Check(CharStore.GetGold(freedAfter)==0 && Count(freedAfter,3030)==0 &&
    CharStore.GetInventory(freedAfter).Single(i=>i.Slot==121).ItemId==3134 &&
    Decode(freedPlan)!.Value.Slot==121,"consumed material slot can be atomically reused for output");
var lockedOutput=Edit(Fixture(50,(121,3030,2),(122,3134,10)),r=>
    r["inventory_locks"]=new JsonObject{["122"]=true});
var nextOutput=Plan(lockedOutput,5057,1)!;
Check(Field<int>(nextOutput,"Slot")==123 && Count(After(lockedOutput,nextOutput),3134)==11,
    "locked output stack is not modified; another legal cell used");
var large=Fixture(4000000,(121,3030,65535));
var largePlan=Plan(large,5057,65535)!;var largeAfter=After(large,largePlan);
Check(Count(largeAfter,3134)==65535 && CharStore.GetGold(largeAfter)==4000000-50*65535 &&
    Decode(largePlan)!.Value.Quantity==65535,"U16 maximum uses non-overflowing exact costs and reward");

var gentSplit=Gent(split);
var gentMerged=Plan(gentSplit,5057,5,6,0)!;
Check(Field<byte[]>(gentMerged,"Ack").SequenceEqual(Field<byte[]>(Plan(gentSplit,5057,5)!,"Ack")) &&
    Plan(Gent(oneLocked),5057,5,6,0)==null &&
    Plan(Gent(full),5057,1,6,0)==null &&
    Plan(Gent(Fixture(49,(121,3030,1))),5057,1,6,0)==null,
    "Melvin preserves split stack delta, locked input, full bag and insufficient gold protection");

Console.WriteLine($"Roger/Melvin production C25: {checks} assertions passed (synthetic state, no database/client).");
