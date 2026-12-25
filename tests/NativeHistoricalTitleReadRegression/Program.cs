using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

// Native historical title requirements are read from existing completion
// flags only. This test does not accept quests, create reward/mail plans,
// clear quests or save a character. All snapshots are synthetic.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok) throw new InvalidOperationException("FAIL "+label);
    checks++; Console.WriteLine("PASS "+label);
}
(uint Title,uint Prior,int Minimum)[] expected=[
    (6501,4303,10),
    (6502,3,10),
    (6503,1028,10),
    (6504,4,10),
    (6505,5,10),
    (6506,6,10),
    (6507,59,10),
    (6508,2,10),
    (6509,4423,10),
    (6510,60,10),
    (6512,1,10),
    (6513,446,10),
    (6515,10,10),
    (6516,11,10),
    (6517,12,10),
    (6518,13,10),
    (6519,14,10),
    (6520,15,10),
    (6521,21,10),
    (6522,24,10),
    (6523,4572,10),
    (6524,25,10),
    (6525,26,10),
    (6526,58,10),
    (6527,93,10),
    (6528,5850,10),
    (6529,5851,10),
    (6530,5852,10),
    (6545,3606,10),
    (6549,399,10),
    (6550,403,10),
    (6551,400,10),
    (6552,401,10),
    (6553,402,10),
    (6554,1332,10),
    (6652,4392,10),
    (6653,4393,10),
    (6654,4394,10),
    (6655,4395,10),
    (6656,4396,10),
    (6657,4397,10),
    (6658,4541,10),
    (6659,4550,10),
    (6660,4551,10),
    (6661,4552,10),
    (6662,4553,10),
    (6698,10001,10),
    (6726,10002,10),
    (6727,10003,10),
    (6728,10004,10),
    (6729,10005,10),
    (6730,10006,10),
    (6731,10007,10),
    (6732,10008,10),
    (6733,10009,10),
    (6734,10010,10),
    (6735,3058,85),
    (6736,3059,85),
    (6737,3060,85),
    (6738,3061,85),
    (6739,3062,85),
    (6740,3063,85),
    (6771,2882,86),
    (6772,2883,86),
    (6773,2884,87),
    (6774,2885,87),
    (6775,2886,87),
    (6776,2887,88)
];
CharRow Fixture(int level,params uint[] complete)
{
    var state=JsonNode.Parse(CharStore.NewState(0,level,0))!.AsObject();
    state["tutorial_finished"]=true;
    state["accepted_quests"]=new JsonArray();
    state["completed_quests"]=JsonSerializer.SerializeToNode(complete);
    return new CharRow(1,"synthetic_history_read",0,"历史称号审",level,0,state.ToJsonString());
}
using var stream=typeof(QuestCatalog).Assembly.GetManifestResourceStream(
    typeof(QuestCatalog).Assembly.GetManifestResourceNames().Single(n=>n.EndsWith(".quest-catalog.json")||n=="quest-catalog.json"))!;
using var document=JsonDocument.Parse(stream);
var catalogue=document.RootElement.EnumerateArray().ToDictionary(q=>q.GetProperty("Id").GetUInt32());
Check(expected.Length==68 && expected.Select(x=>x.Title).Distinct().Count()==68,
    "native historical title rows FIX-0001");
foreach(var (title,prior,minimum) in expected)
{
    Check(catalogue.TryGetValue(title,out var q)&&q.GetProperty("Min").GetInt32()==minimum&&
        q.GetProperty("Grade").GetString()=="`[title]`"&&!catalogue.ContainsKey(prior)&&TitleBook.Handles(title),
        "native title offer metadata and unavailable historical prerequisite "+title);
    var no=Fixture(minimum,3145u);
    var low=Fixture(minimum-1,prior);
    var yes=Fixture(minimum,prior);
    string before=yes.StateJson;
    Check(!TitleBook.HistoryAllows(title,CharStore.GetCompletedQuests(no).ToHashSet())&&
        !QuestCatalog.RequirementsMet(no,title)&&TitleBook.Remaining(no,title)==1,
        "unrelated completion does not satisfy historical title "+title);
    Check(TitleBook.HistoryAllows(title,CharStore.GetCompletedQuests(low).ToHashSet())&&
        TitleBook.Remaining(low,title)==1,
        "historical flag alone below original level does not satisfy objective "+title);
    Check(TitleBook.HistoryAllows(title,CharStore.GetCompletedQuests(yes).ToHashSet())&&
        QuestCatalog.RequirementsMet(yes,title)&&TitleBook.Remaining(yes,title)==0&&
        CharStore.GetCompletedQuests(yes).SequenceEqual(new[]{prior})&&yes.StateJson==before,
        "explicit original historical flag satisfies read only, title is not completed "+title);
}
foreach(uint removed in new uint[]{6511,6514,6538})
{
    var row=Fixture(100,3145u);
    Check(catalogue.ContainsKey(removed)&&!TitleBook.HistoryAllows(removed,CharStore.GetCompletedQuests(row).ToHashSet())&&
        !QuestCatalog.RequirementsMet(row,removed),
        "legacy script present but removed native title slot unavailable "+removed);
}
Console.WriteLine($"Native historical title read: {checks} assertions passed; no title completion or reward operations.");
