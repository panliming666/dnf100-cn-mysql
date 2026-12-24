using System.Text.Json.Nodes;
using FreshRoot;
using P=FreshRoot.GiteeLoginGiftPlanner;
using Status=FreshRoot.GiteeLoginGiftPlanner.Status;
using Scope=FreshRoot.GiteeLoginGiftPlanner.Scope;
using Cohort=FreshRoot.GiteeLoginGiftPlanner.Cohort;
using ReceiptState=FreshRoot.GiteeLoginGiftPlanner.ReceiptState;

int checks=0;
void Check(bool yes,string name){if(!yes)throw new InvalidOperationException("FAIL "+name);Console.WriteLine("PASS "+name);checks++;}
var start=new DateTimeOffset(2026,12,24,8,0,0,TimeSpan.Zero);
var end=start.AddDays(2);var now=start.AddDays(1);
const long id=42;
var newGift=new P.Gift(true,"新角色测试礼","合成文本",10,[new(3300,5)]);
var oldGift=new P.Gift(true,"老角色测试礼","合成文本",20,[new(3221,2)]);
var off=new P.Gift(false,"","",0,[]);
var a=new P.Activity(id,"合成活动",true,start,end,Scope.PerCharacter,newGift,oldGift);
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
P.Receipt[] none=[];CharRow[] roster=[old,newer];
P.Receipt Rec(P.ClaimKey key,int cid,ReceiptState state=ReceiptState.Delivered)=>new(key,cid,state);
P.Decision Eval(CharRow role,P.Activity? cfg=null,IReadOnlyList<CharRow>? roles=null,
    IReadOnlyCollection<P.Receipt>? receipts=null,DateTimeOffset? time=null)=>
    P.Evaluate(cfg??a,role,roles??roster,receipts??none,time??now);
Check(P.Evaluate(null,null,null,null,now).Status==Status.Disabled&&P.Evaluate(P.Activity.Disabled,null,null,null,now).Status==Status.Disabled,"default or missing config has no effects even without players");
Check(Eval(newer,a with{Enabled=false,NewCharacterGift=off,ExistingCharacterGift=off}).Status==Status.Disabled,"disabled campaign may have both cohorts disabled");
Check(Eval(newer,a with{Id=0}).Status==Status.InvalidConfiguration,"unsaved zero campaign id not eligible to plan");
Check(Eval(newer,a with{Name=""}).Status==Status.InvalidConfiguration&&Eval(newer,a with{Name=new string('名',61)}).Status==Status.InvalidConfiguration,"campaign name required and at most sixty characters");
Check(Eval(newer,a with{NewCharacterGift=null}).Status==Status.InvalidConfiguration&&Eval(newer,a with{ExistingCharacterGift=null}).Status==Status.InvalidConfiguration,"both cohort mail objects remain explicit");
Check(Eval(newer,a with{NewCharacterGift=off,ExistingCharacterGift=off}).Status==Status.InvalidConfiguration,"enabled campaign must enable at least one cohort");
Check(Eval(newer,a with{NewCharacterGift=off}).Status==Status.CohortDisabled&&Eval(old,a with{NewCharacterGift=off}).Plan!.Gift.Title==oldGift.Title,"disabled new cohort does not change enabled old cohort");
Check(Eval(newer,a with{ExistingCharacterGift=off}).Status==Status.ReadyForFurtherValidation&&Eval(old,a with{ExistingCharacterGift=off}).Status==Status.CohortDisabled,"new-only campaign leaves old cohort without plan");
Check(Eval(newer,a with{ClaimScope=(Scope)42}).Status==Status.InvalidConfiguration,"unknown scope rejected");
Check(Eval(newer,a with{EndUtc=start}).Status==Status.InvalidConfiguration&&P.PrepareWindow(start,start,now)==null,"invalid ending rejected");
var defaultWindow=P.PrepareWindow(null,null,now)!;
Check(defaultWindow.StartUtc==now&&defaultWindow.EndUtc==null,"omitted start defaults supplied server clock and end stays optional");
var msWindow=P.PrepareWindow(start.AddMilliseconds(500),end,now)!;
Check(msWindow.StartUtc==start.AddMilliseconds(500)&&msWindow.EndUtc==end,"stored milliseconds and supplied end remain explicit");
Check(Eval(old,time:start.AddTicks(-1)).Status==Status.OutsideWindow&&Eval(old,time:start).Status==Status.ReadyForFurtherValidation,"reference active window starts inclusively");
Check(Eval(newer,time:end).Status==Status.OutsideWindow&&Eval(newer,time:end.AddSeconds(1)).Status==Status.OutsideWindow,"reference end boundary exclusive");
Check(Eval(newer,a with{EndUtc=null},time:now.AddDays(10)).Status==Status.ReadyForFurtherValidation,"explicit open-ended window");

var po=Eval(old).Plan!;var pn=Eval(newer).Plan!;
Check(po.Cohort==Cohort.ExistingCharacter&&po.Gift.Title==oldGift.Title&&po.Gift.Gold==20,"old role qualified exactly before start");
Check(pn.Cohort==Cohort.NewCharacter&&pn.Gift.Title==newGift.Title&&pn.Gift.Attachments.Single().ItemId==3300,"new role qualified exactly after start");
Check(Eval(exact,roles:[exact],time:start).Plan!.Cohort==Cohort.NewCharacter,"creation time equal to start qualifies new in original rule");
Check(Eval(exact,a with{StartUtc=msWindow.StartUtc},roles:[exact],time:msWindow.StartUtc).Plan!.Cohort==Cohort.NewCharacter,"reference cohort comparison uses Unix seconds even when activity starts at subsecond");
Check(po.Claim!=pn.Claim&&pn.Claim.CampaignId==id&&pn.Claim.ScopeKey=="character:12"&&pn.AccountId==newer.AccountId,"exact reference role scope key and separate actual recipient identity");
var roleReceipt=Rec(pn.Claim,newer.Id);
Check(Eval(newer,receipts:[roleReceipt]).Status==Status.AlreadyReceived&&Eval(old,receipts:[roleReceipt]).Status==Status.ReadyForFurtherValidation,"role delivered claim blocks itself not sibling");
var modified=a with{NewCharacterGift=newGift with{Title="修改内容",Gold=99}};
Check(Eval(newer,modified,receipts:[roleReceipt]).Status==Status.AlreadyReceived,"editing contents never creates new claim identity");
Check(Eval(newer,a with{Id=id+1},receipts:[roleReceipt]).Status==Status.ReadyForFurtherValidation,"new distinct campaign does not reuse old claim");
var account=a with{ClaimScope=Scope.PerAccount};var pa=Eval(newer,account).Plan!;
Check(pa.CharacterId==newer.Id&&pa.Cohort==Cohort.ExistingCharacter&&pa.Gift.Gold==20,"oldest sibling classifies account while entering role is recipient");
Check(Eval(newer,account,roles:[newer,old]).Plan!.Claim==Eval(old,account).Plan!.Claim&&pa.Claim.ScopeKey=="account:gift-test-a","exact reference account scope unaffected by roster ordering or entering role");
var accountReceipt=Rec(pa.Claim,newer.Id);
Check(Eval(old,account,receipts:[accountReceipt]).Status==Status.AlreadyReceived&&Eval(newer,account,receipts:[accountReceipt]).Status==Status.AlreadyReceived,"delivered account receipt prevents sibling resend");
Check(Eval(other,account,roles:[other],receipts:[accountReceipt]).Plan!.Cohort==Cohort.NewCharacter,"separate account independently classified");
Check(Eval(newer,account,receipts:[roleReceipt]).Status==Status.ReceiptConflict&&Eval(newer,receipts:[accountReceipt]).Status==Status.ReceiptConflict,"intentional safety boundary: scope switch cannot bypass prior claims");
var pendingRole=Rec(pn.Claim,newer.Id,ReceiptState.Pending);
var pendingDecision=Eval(newer,modified,receipts:[pendingRole]);
Check(pendingDecision.Status==Status.ResumePendingForFurtherValidation&&pendingDecision.Plan==null,"pending same-recipient only resumes original idempotent command, does not create edited new grant");
var pendingAccount=Rec(pa.Claim,newer.Id,ReceiptState.Pending);
Check(Eval(old,account,receipts:[pendingAccount]).Status==Status.PendingOtherRecipient&&Eval(newer,account,receipts:[pendingAccount]).Status==Status.ResumePendingForFurtherValidation,"pending account reservation may resume only for same original recipient");
Check(Eval(old,account,receipts:[Rec(pa.Claim,newer.Id,ReceiptState.Failed)]).Status==Status.ReadyForFurtherValidation,"explicit failed account receipt may be reserved by another current role");
Check(Eval(newer,receipts:[roleReceipt,roleReceipt]).Status==Status.ReceiptConflict&&Eval(newer,receipts:[Rec(pn.Claim,old.Id)]).Status==Status.ReceiptConflict,"duplicate or impossible receipt identities rejected");

var missing=Role(15,old.AccountId,null);var future=Role(16,old.AccountId,now.AddDays(1).ToUnixTimeSeconds());
Check(Eval(missing,roles:[missing]).Status==Status.UnknownCreationTime&&Eval(future,roles:[future]).Status==Status.UnknownCreationTime,"unknown or future role creation fails closed");
Check(Eval(newer,account,roles:[newer,missing]).Status==Status.UnknownCreationTime&&Eval(newer,account,roles:[newer,future]).Status==Status.UnknownCreationTime,"oldest-account classification requires every known date");
Check(Eval(newer,account,roles:[newer,exact]).Plan!.Cohort==Cohort.NewCharacter,"earliest account timestamp equal to start belongs to new cohort");
Check(Eval(newer,roles:[old]).Status==Status.UnknownRecipient&&Eval(newer,roles:[newer,newer]).Status==Status.UnknownRecipient&&Eval(newer,roles:[newer,other]).Status==Status.UnknownRecipient,"missing, duplicate, foreign roster rejected");
Check(Eval(newer,roles:[Role(newer.Id,newer.AccountId,start.AddSeconds(8).ToUnixTimeSeconds())]).Status==Status.UnknownCreationTime,"stale selected identity rejected");
Check(P.Evaluate(a,newer,roster,null,now).Status==Status.ReceiptConflict,"absent durable receipt list not treated as empty");
Check(Eval(newer,receipts:[roleReceipt with{State=(ReceiptState)99}]).Status==Status.ReceiptConflict,"malformed claim status fails closed");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Gold=-1}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=newGift with{Gold=2_000_000_001L}}).Status==Status.InvalidConfiguration,"reference gold range zero to two billion");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(3300,0)]}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{ExistingCharacterGift=off with{Gold=-1}}).Status==Status.InvalidConfiguration,"invalid attachments and even disabled template scalars rejected");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(490840000,1)]}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=newGift with{Attachments=[new(uint.MaxValue,1)]}}).Status==Status.InvalidConfiguration,"native reserved and temporary identifiers rejected for future planning");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Title=new string('字',61)}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=newGift with{Body=new string('字',481)}}).Status==Status.InvalidConfiguration,"reference title and body length bounds");
Check(Eval(newer,a with{NewCharacterGift=newGift with{Title="bad\0title"}}).Status==Status.InvalidConfiguration&&Eval(newer,a with{NewCharacterGift=new(true,"空","",0,[])}).Status==Status.InvalidConfiguration,"control title or missing enabled body rejected");
Check(Eval(newer,a with{NewCharacterGift=new(true,"纯文字","合成正文",0,[])}).Status==Status.ReadyForFurtherValidation&&Eval(newer,a with{NewCharacterGift=new(true,"金币邮件","合成正文",1,[])}).Status==Status.ReadyForFurtherValidation,"reference text-only and gold-only content supported as candidates");
var mutable=new[]{new P.Attachment(3300,5)};
var frozen=Eval(newer,a with{NewCharacterGift=newGift with{Attachments=mutable}}).Plan!;
mutable[0]=new(3221,100);
Check(frozen.Gift.Attachments.Single().ItemId==3300&&frozen.Gift.Attachments.Single().Count==5,"proposed contents do not alias mutable attachment array");
var before=newer.StateJson;_ = Eval(newer);_ = Eval(newer,account);
Check(newer.StateJson==before&&roster[1]==newer&&none.Length==0,"pure repeated planning changes neither role nor receipts");
Console.WriteLine($"GM_LOGIN_GIFT_PLAN_REGRESSION_PASS {checks} assertions");
