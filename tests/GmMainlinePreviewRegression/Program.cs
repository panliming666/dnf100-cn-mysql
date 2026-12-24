using System.Reflection;
using System.Text;
using System.Text.Json;
using FreshRoot;

Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
int checks=0;
void Check(bool ok,string label){if(!ok)throw new InvalidOperationException("FAIL "+label);checks++;Console.WriteLine("PASS "+label);}
var preview=typeof(PastQuests).GetMethod("GmMainlinePreview",BindingFlags.NonPublic|BindingFlags.Static)
    ??throw new InvalidOperationException("Missing actual production preview.");
CharRow Role(int level=2,bool tutorial=true,int job=0,int grow=0,uint[]? done=null,uint[]? active=null)=>
    new(65501,"synthetic-mainline",0,"合成预览",level,job,JsonSerializer.Serialize(new
    {
        level,job,grow_type=grow,tutorial_finished=tutorial,
        completed_quests=done??[],accepted_quests=active??[],
        gold=123,exp=100,inventory=new[]{new[]{0,3300,4}},sp_spent=1
    }));
JsonElement Read(CharRow row)=>JsonSerializer.SerializeToElement(preview.Invoke(null,[row])!);
bool Eligible(JsonElement view)=>view.GetProperty("Eligible").GetBoolean();
uint[] Ids(JsonElement view)=>view.GetProperty("Ids").EnumerateArray().Select(x=>x.GetUInt32()).ToArray();
var initial=Role();string snapshot=initial.StateJson;
var result=Read(initial);var ids=Ids(result);
Check(Eligible(result)&&ids.Contains(3145u)&&ids.Contains(4873u),"native initialized Lv2 tutorial-complete root candidates and real predecessor");
Check(result.GetProperty("Count").GetInt32()==ids.Length&&ids.SequenceEqual(ids.Distinct().Order())&&!result.TryGetProperty("Token",out _),
    "only sorted candidate IDs and count, never a completion/write token");
Check(initial.StateJson==snapshot&&JsonElement.DeepEquals(result,Read(initial)),"pure preview is deterministic and never alters the synthetic role state or assets");
Check(!Eligible(Read(Role(1)))&&!Eligible(Read(Role(2,false))),"level1 or unfinished tutorial always rejects");
Check(!Eligible(Read(initial with{StateJson="{\"level\":2,\"job\":0,\"grow_type\":0,\"tutorial_finished\":true}"})),
    "uninitialized missing quest arrays fails closed");
Check(!Eligible(Read(initial with{StateJson="{\"level\":99,\"job\":0,\"grow_type\":0,\"tutorial_finished\":true,\"accepted_quests\":[],\"completed_quests\":[]}"})),
    "inconsistent authenticated role level cannot widen the preview");
Check(!Eligible(Read(Role(done:[3145,3145])))&&!Eligible(Read(Role(done:[3145],active:[3145]))),
    "duplicate or conflicting persisted quest identities are not silently normalized");
var level3=Role(3,done:[3145,4873]);var level3View=Read(level3);var level3Ids=Ids(level3View);
Check(Eligible(level3View)&&!level3Ids.Contains(3145u)&&!level3Ids.Contains(4873u),"completed flags are not reintroduced");
Check(level3Ids.Contains(3146u)&&level3Ids.Contains(3157u)&&level3Ids.Contains(3054u),
    "verified current-level root3146 and both real children are included atomically in the pure preview");
Check(!Ids(Read(Role(2,done:[3145,4873]))).Contains(3146u),"level below exact native requirement cannot include parent or children");
var selected=Role(2,active:[3145]);Check(Ids(Read(selected)).Contains(3145u),
    "already accepted eligible ordinary main quest is an admissible preview, not an automatic write");
var hidden=Role(2,done:[3145,3156]);Check(!Ids(Read(hidden)).Contains(4873u),"confirmed native hide flag prevents obsolete quest offer");
var high=Role(100,job:11,grow:0,done:[3867]);var highView=Read(high);var highIds=Ids(highView);
Check(Eligible(highView)&&!highIds.Any(id=>id is 3868 or 3869 or 3870 or 3871 or 3872 or 3873 or 3874),
    "question and dependent answers never choose a default or fabricate a faction");
Check(!highIds.Any(id=>id is 999 or 6423),
    "preview excludes native transfer/awakening reward paths");
Console.WriteLine($"GM_MAINLINE_PREVIEW_PASS {checks} assertions");
