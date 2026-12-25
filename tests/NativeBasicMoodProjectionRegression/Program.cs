using System.Buffers.Binary;
using System.Reflection;
using System.Text.Json.Nodes;
using FreshRoot;

// CN100 ordinary mood read/projection only. Synthetic in-memory snapshots
// never call save/select, title or event unlock, player/session or database.
int checks=0;
void Check(bool valid,string label)
{
    if(!valid)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
const int moodOffset=617;
var project=typeof(GameServer).GetMethod("WriteSceneMood",BindingFlags.Static|BindingFlags.NonPublic)
    ??throw new InvalidOperationException("source mood encoder missing");
void Project(byte[] dest,CharRow? row)=>project.Invoke(null,new object?[]{dest,row});
CharRow Fixture(string? raw)
{
    var state=JsonNode.Parse(CharStore.NewState(0,100,0))!.AsObject();
    if(raw==null)state.Remove("mood_id");
    else state["mood_id"]=JsonNode.Parse(raw);
    return new CharRow(1,"synthetic_native_mood",0,"心情审",100,0,state.ToJsonString());
}
var samples=new List<(string Label,CharRow? Row,ushort Expected)>();
for(ushort id=0;id<=9;id++)
{
    Check(CharStore.IsBasicMood(id),"native unconditional basic mood "+id);
    samples.Add(("saved "+id,Fixture(id.ToString()),id));
}
Check(!CharStore.IsBasicMood(10)&&!CharStore.IsBasicMood(ushort.MaxValue),
    "native extra mood range is not classified unconditional");
samples.AddRange(new (string,CharRow?,ushort)[]{
    ("no selection",Fixture(null),0),
    ("null",Fixture("null"),0),
    ("nonbasic 10",Fixture("10"),0),
    ("max ushort",Fixture("65535"),0),
    ("outside ushort",Fixture("65536"),0),
    ("negative",Fixture("-1"),0),
    ("fractional",Fixture("2.5"),0),
    ("string not number",Fixture("\"3\""),0),
    ("object",Fixture("{}"),0),
    ("boolean",Fixture("true"),0),
    ("absent character",null,0)});
foreach(var (label,row,expected) in samples)
{
    string? original=row?.StateJson;
    Check(CharStore.BasicMood(row)==expected,label+" native saved mood read");
    foreach(var (source,scene) in new[]{(S100LogBytes.TownUserInfo637,"town"),(S100LogBytes.DungeonOp2_637,"dungeon")})
    {
        byte[] template=(byte[])source.Clone();
        if(source.Length!=637||source[moodOffset+2]!=255)
            throw new InvalidOperationException("FAIL original Mode0 source shape");
        Project(template,row);
        Check(BinaryPrimitives.ReadUInt16LittleEndian(template.AsSpan(moodOffset,2))==expected&&
            template.AsSpan(0,moodOffset).SequenceEqual(source.AsSpan(0,moodOffset))&&
            template.AsSpan(moodOffset+2).SequenceEqual(source.AsSpan(moodOffset+2))&&row?.StateJson==original,
            scene+" "+label+" in original Mode0 field only, no state changes");
    }
}
var value=Fixture("7");
var wrongSize=S100LogBytes.TownUserInfo637.Take(636).ToArray();
var wrongMarker=(byte[])S100LogBytes.TownUserInfo637.Clone();wrongMarker[moodOffset+2]=0;
foreach(var (template,label) in new[]{(wrongSize,"wrong size"),(wrongMarker,"wrong action marker")})
{
    byte[] original=(byte[])template.Clone();
    Project(template,value);
    Check(template.SequenceEqual(original),label+" unrelated template preserved exactly");
}
Console.WriteLine($"Native basic mood projection: {checks} assertions passed; only original unconditional mood reads, extended mood entitlement unverified.");
