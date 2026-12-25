using System.Text.Json;
using FreshRoot;

// Native achievement and mood description read only. No account, selection
// request, completion, claiming, refresh, reward or persisted-state action.
int checks=0;
void Check(bool ok,string label)
{
    if(!ok)throw new InvalidOperationException("FAIL "+label);
    checks++;Console.WriteLine("PASS "+label);
}
var rules=ChallengeCatalog.Rules;
Check(rules.Length==178&&rules.Select(r=>r.Id).Distinct().Count()==178&&
    rules.All(r=>ChallengeCatalog.Find(r.Id)==r),
    "original 178 native challenge records and direct lookup");
var emotions=rules.Where(r=>r.Emotion!=0).OrderBy(r=>r.Emotion).Select(r=>(r.Id,r.Emotion,r.Goal)).ToArray();
Check(emotions.SequenceEqual(new[]{(250,34,1),(4,35,10),(60,36,5000000),(43,37,300),(57,38,10)}),
    "five original achievement-mood description mappings; no unlock action");
// Existing hypothetical stored progress flags only. In particular there
// is no account store, Observe/Add, Claim or feature-setting invocation.
const string raw="""
{"Counts":{"1":3,"2":5,"3":7,"4":10,"9":5,"43":299,"250":1,"57":10,"60":4999999},
 "Finished":{"1":1700000100,"2":1700000300,"3":1700000200,"4":1700000400,
             "9":1700000400,"250":1700000300,"57":1700000200},
 "Claimed":[250]}
""";
var ledger=ChallengeLedger.Read(raw);
string before=JsonSerializer.Serialize(ledger);
ChallengeView Read(int id)=>ledger.View(ChallengeCatalog.Find(id)!);
Check(Read(1)==new ChallengeView(1,3,3,true,true,1700000100),
    "existing complete no-item/no-mood achievement is displayed as already claimed");
Check(Read(4)==new ChallengeView(4,10,10,true,false,1700000400)&&
    Read(57)==new ChallengeView(57,10,10,true,false,1700000200),
    "complete but unclaimed mood achievements remain distinct");
Check(Read(250)==new ChallengeView(250,1,1,true,true,1700000300)&&
    Read(9)==new ChallengeView(9,5,5,true,false,1700000400),
    "recorded claim and pending item achievement metadata remain distinct");
Check(Read(43)==new ChallengeView(43,299,300,false,false,0)&&
    Read(60)==new ChallengeView(60,4999999,5000000,false,false,0)&&
    Read(5)==new ChallengeView(5,0,5,false,false,0),
    "incomplete and absent achievement reads never mark completed");
var rows=rules.Select(ledger.View).ToArray();
int Tab(int category)=>category switch
{
    >=1001 and <=1018=>1,
    >=2001 and <=2026 or 10000 or 10001=>2,
    >=3001 and <=3018=>3,
    >=4001 and <=4022=>4,
    _=>throw new InvalidOperationException("unknown source category")
};
int[] tabCounts=[24,78,54,22];
for(int tab=1;tab<=4;tab++)
{
    var items=rules.Where(r=>Tab(r.Category)==tab).ToArray();
    Check(items.Length==tabCounts[tab-1],"original static challenge categories, tab "+tab);
}
Check(rows.Count(r=>r.Completed)==7&&rows.Count(r=>r.Claimed)==4&&
    rows.Where(r=>r.Completed).All(r=>r.FinishedDate>0)&&
    rows.Where(r=>!r.Completed).All(r=>r.FinishedDate==0),
    "only preexisting synthetic completion dates and claim status appear in read projection");
var empty=ChallengeLedger.Read(null);
Check(rules.Select(empty.View).All(r=>r.Count==0&&!r.Completed&&!r.Claimed&&r.FinishedDate==0)&&!empty.Dirty,
    "empty historical ledger has no completion or claim display");
Check(!ledger.Dirty&&JsonSerializer.Serialize(ledger)==before&&ledger.Claimed.SetEquals(new[]{250}),
    "all reads preserve entire synthetic ledger and recorded claim metadata");
Console.WriteLine($"Native challenge panel read: {checks} assertions passed; pure original catalog and existing display fields only.");