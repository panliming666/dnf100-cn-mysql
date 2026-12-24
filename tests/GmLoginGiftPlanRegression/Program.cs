using System.Text.Json.Nodes;
using FreshRoot;
using P=FreshRoot.GiteeLoginGiftPlanner;
using Status=FreshRoot.GiteeLoginGiftPlanner.Status;
using Scope=FreshRoot.GiteeLoginGiftPlanner.Scope;
using Cohort=FreshRoot.GiteeLoginGiftPlanner.Cohort;

int checks=0;
void Check(bool yes,string name){if(!yes)throw new InvalidOperationException("FAIL "+name);Console.WriteLine("PASS "+name);checks++;}
var start=new DateTimeOffset(2026,12,24,8,0,0,TimeSpan.Zero);
var end=start.AddDays(2);var now=start.AddDays(1);
var id=new Guid("aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee");
var newGift=new P.Gift("新角色测试礼","合成文本",10,[new(3300,5)]);
var oldGift=new P.Gift("老角色测试礼","合成文本",20,[new(3221,2)]);
var a=new P.Activity(id,true,start,end,Scope.PerCharacter,newGift,oldGift);
CharRow Role(int cid,string account,long? created)
{
    var root=new JsonObject{["gold"]=777,["inventory"]=new JsonArray(new JsonArray(121,3300,6))};
    if(created.HasValue)root["created"]=created.Value;
    return new CharRow(cid,account,0,"合成角色"+cid,20,0,root.ToJsonString());
}
var old=Role(11,"gift-test-a",start.AddSeconds(-1).ToUnixTimeSeconds());
var newer=Role(12,"gift-test-a",start.AddSeconds(1).ToUnixTimeSeconds());
var other=Role(13,"gift-test-b",start.AddSeconds(2).ToUnixTimeSeconds());
var exact=Role(14,"gift-test-a",start.ToUnixTimeSeconds());
P.ClaimKey[] none=[];CharRow[] roster=[old,newer];
P.Decision Eval(CharRow role,P.Activity? cfg=null,IReadOnlyList<CharRow>? roles=null,
    IReadOnlyCollection<P.ClaimKey>? receipts=null,DateTimeOffset? time=null)=>
    P.Evaluate(cfg??a,role,roles??roster,receipts??none,time??now);
Check(P.Evaluate(null,null,null,null,now).Status==Status.Disabled&&P.Evaluate(P.Activity.Disabled,null,null,null,now).Status==Status.Disabled,"default or missing config has no effects even without players");
Check(Eval(newer,a with{Enabled=false}).Status==Status.Disabled,"disabled activity never plans");
Check(Eval(newer,a with{Id=Guid.Empty}).Status==Status.InvalidConfiguration,"stable activity identity required");
Check(Eval(newer,a with{NewCharacterGift=null}).Status==Status.InvalidConfiguration&&Eval(newer,a with{ExistingCharacterGift=null}).Status==Status.InvalidConfiguration,"both cohort contents explicit");
Check(Eval(newer,a with{ClaimScope=(Scope)42}).Status==Status.InvalidConfiguration,"unknown scope rejected");
Check(Eval(newer,a with{EndUtc=start}).Status==Status.InvalidConfiguration&&Eval(newer,a with{StartUtc=start.AddMilliseconds(1)}).Status==Status.InvalidConfiguration,"bad/subsecond window refused");
Check(Eval(newer,time:start.AddSeconds(-1)).Status==Status.OutsideWindow&&Eval(newer,time:start).Status==Status.OutsideWindow,"before and uncertain exact start edge do not plan");
Check(Eval(newer,time:end).Status==Status.OutsideWindow&&Eval(newer,time:end.AddSeconds(1)).Status==Status.OutsideWindow,"end boundary and later do not plan");
Check(Eval(newer,a with{EndUtc=null},time:now.AddDays(10)).Status==Status.ReadyForFurtherValidation,"explicit open-ended window");

var po=Eval(old).Plan!;var pn=Eval(newer).Plan!;
Check(po.Cohort==Cohort.ExistingCharacter&&po.Gift.Title==oldGift.Title&&po.Gift.Gold==20,"old role receives candidate old content");
Check(pn.Cohort==Cohort.NewCharacter&&pn.Gift.Title==newGift.Title&&pn.Gift.Attachments.Single().ItemId==3300,"new role receives candidate new content");
Check(Eval(exact,roles:[exact]).Status==Status.CreationBoundaryUnconfirmed,"exact birth/start equality is unresolved rather than guessed");
Check(po.Claim!=pn.Claim&&pn.Claim.AccountId==newer.AccountId&&pn.Claim.CharacterId==newer.Id,"distinct role claim keys");
Check(Eval(newer,receipts:[pn.Claim]).Status==Status.AlreadyReceived&&Eval(old,receipts:[pn.Claim]).Status==Status.ReadyForFurtherValidation,"one role claim blocks itself, not sibling");
var modified=a with{NewCharacterGift=newGift with{Title="修改内容",Gold=99}};
Check(Eval(newer,modified,receipts:[pn.Claim]).Status==Status.AlreadyReceived,"editing contents never creates new claim identity");
Check(Eval(newer,a with{Id=new Guid("bbbbbbbb-cccc-4ddd-8eee-ffffffffffff")},receipts:[pn.Claim]).Status==Status.ReadyForFurtherValidation,"new distinct activity does not reuse old claim");
var account=a with{ClaimScope=Scope.PerAccount};var pa=Eval(newer,account).Plan!;
Check(pa.CharacterId==newer.Id&&pa.Cohort==Cohort.ExistingCharacter&&pa.Gift.Gold==20,"oldest sibling classifies whole account while current role is recipient");
Check(Eval(newer,account,roles:[newer,old]).Plan!.Claim==Eval(old,account).Plan!.Claim&&pa.Claim.CharacterId==0&&pa.Claim.Created==0,"account key unaffected by roster order or entering sibling");
Check(Eval(old,account,receipts:[pa.Claim]).Status==Status.AlreadyReceived&&Eval(newer,account,receipts:[pa.Claim]).Status==Status.AlreadyReceived,"account receipt prevents sibling re-entry resend");
Check(Eval(other,account,roles:[other],receipts:[pa.Claim]).Plan!.Cohort==Cohort.NewCharacter,"separate account independently classified");
Check(Eval(newer,account,receipts:[pn.Claim]).Status==Status.ReceiptConflict&&Eval(newer,receipts:[pa.Claim]).Status==Status.ReceiptConflict,"scope switch cannot bypass prior receipt");
Check(Eval(newer,receipts:[pn.Claim with{Created=pn.Claim.Created-1}]).Status==Status.ReceiptConflict,"reused role identity claim conflict");
var missing=Role(15,old.AccountId,null);var future=Role(16,old.AccountId,now.AddDays(1).ToUnixTimeSeconds());
Check(Eval(missing,roles:[missing]).Status==Status.UnknownCreationTime&&Eval(future,roles:[future]).Status==Status.UnknownCreationTime,"unknown or future role creation fails closed");
Check(Eval(newer,account,roles:[newer,missing]).Status==Status.UnknownCreationTime&&Eval(newer,account,roles:[newer,future]).Status==Status.UnknownCreationTime,"account oldest classification requires all known creation times");
Check(Eval(newer,account,roles:[newer,exact]).Status==Status.CreationBoundaryUnconfirmed,"earliest-account equality not guessed");
Check(Eval(newer,roles:[old]).Status==Status.UnknownRecipient&&Eval(newer,roles:[newer,newer]).Status==Status.UnknownRecipient&&Eval(newer,roles:[newer,other]).Status==Status.UnknownRecipient,"missing, duplicate, foreign roster rejected");
Check(Eval(newer,roles:[Role(newer.Id,newer.AccountId,start.AddSeconds(8).ToUnixTimeSeconds())]).Status==Status.UnknownCreationTime,"stale selected identity rejected");
Check(P.Evaluate(a,newer,roster,null,now).Status==Status.ReceiptConflict,"absent durable claim evidence not treated as empty");
Check(Eval(newer,receipts:[pn.Claim with{Scope=(Scope)99}]).Status==Status.ReceiptConflict,"malformed claim fails closed");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Gold=-1}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=newGift with{Gold=(long)int.MaxValue+1}}).Status==Status.InvalidConfiguration,"invalid grant gold bounds");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(3300,0)]}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(3300,1),new(3300,2)]}}).Status==Status.InvalidConfiguration,"zero and duplicate attachment scalar plans refused");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(490840000,1)]}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(uint.MaxValue,1)]}}).Status==Status.InvalidConfiguration,"existing temporary/reserved item identifiers rejected");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Title="bad\0title"}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=new("空","",0,[])}).Status==Status.InvalidConfiguration,"control title and wholly empty gift rejected");
var mutable=new[]{new P.Attachment(3300,5)};
var frozen=Eval(newer,a with{NewCharacterGift=newGift with{Attachments=mutable}}).Plan!;
mutable[0]=new(3221,100);
Check(frozen.Gift.Attachments.Single().ItemId==3300&&frozen.Gift.Attachments.Single().Count==5,"proposed attachment content does not alias mutable config");
var before=newer.StateJson;_ = Eval(newer);_ = Eval(newer,account);
Check(newer.StateJson==before&&roster[1]==newer&&none.Length==0,"pure repeated planning changes neither role nor receipt collection");
Console.WriteLine($"GM_LOGIN_GIFT_PLAN_REGRESSION_PASS {checks} assertions");
