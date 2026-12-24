using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;

int checks=0;
void Check(bool ok,string label)
{
    if (!ok) throw new InvalidOperationException("FAIL "+label);
    checks++;
    Console.WriteLine("PASS "+label);
}
var now = new DateTimeOffset(2026,12,24,8,0,0,TimeSpan.Zero);
Check(!GmPanelRates.FreeTickets && !GmPanelRates.UnlimitedEntries, "native admission uses normal tickets and quotas");

var modes=new (string Name,bool Sirocco,long Ticket,uint[] Starts)[]
{
    ("Ozma normal",false,490021188,[100000592,100000593,100000594,100000595,100000602,100000604,100000605,100000606]),
    ("Ozma guide/squad same-price",false,490021190,[100000593,100000594,100000595,100000604,100000605,100000606,400001551,400001553,400001556,400001558]),
    ("Sirocco normal",true,10316036,[100000231,100000232,100000233,100000234]),
    ("Sirocco hard",true,490018323,[100000343,100000344,100000345,100000346]),
    ("Sirocco guide/squad same-price",true,10316916,[100000387,100000447])
};
foreach(var mode in modes)
{
    var row=RaidRegressionFixture.Row(1,mode.Ticket);
    string original=row.StateJson;
    var plan=CharStore.PlanRaidTicket(row,mode.Ticket,now,out int slot);
    Check(plan!=null && slot==65 && row.StateJson==original &&
          CharStore.GetInventory(row).Single(i=>i.ItemId==mode.Ticket).Count==2 &&
          CharStore.GetInventory(row with {StateJson=plan!}).Single(i=>i.ItemId==mode.Ticket).Count==1,
          mode.Name+" original ticket plan debits exactly one, without mutating prior row");
    var counts=CharStore.GetDungeonCounts(row with {StateJson=plan!},now);
    Check(mode.Sirocco?counts.SiroccoRaidDaily==1 && counts.SiroccoRaidWeekly==0 && counts.OzmaDaily==0:
          counts.OzmaDaily==1 && counts.OzmaWeekly==0 && counts.SiroccoRaidDaily==0,
          mode.Name+" entry plan increments only its daily counter, not clear count");
    Check(CharStore.PlanRaidTicket(row with {StateJson=plan!},mode.Ticket,now,out _)==null,
        mode.Name+" same-day spent quota cannot be planned twice");
    Check(CharStore.PlanRaidTicket(row with {StateJson=plan!},mode.Ticket,now.AddDays(1),out _)!=null,
        mode.Name+" next native day permits a fresh ticket while weekly allowance remains");

    var admission=RaidAdmission.Prepare([row],mode.Sirocco,now);
    Check(admission!=null && admission.Paid==0 && admission.Members.SequenceEqual(new[]{(row.Id,row.AccountId)}),
          mode.Name+" admits only the actual stable owner, without payment during preview");
    var run=RaidRegressionFixture.Session(admission!,mode.Sirocco,now);
    uint[] selection=RaidRegressionFixture.Selection(run,admission!,now);
    Check(selection.SequenceEqual(mode.Starts) && mode.Starts.All(admission!.Allows),
        mode.Name+" exact eligible starting maps match actual mode and stage");
    Check(!admission!.Allows(mode.Sirocco?100000592u:100000231u) &&
          !admission.Allows(mode.Sirocco?100000269u:100000612u) && !admission.Follow(mode.Starts[0]),
        mode.Name+" unrelated raid, later phase and unpaid follow are rejected");
    Check(RaidRegressionFixture.Selection(run,admission,now).SequenceEqual(selection) && admission.Paid==0,
        mode.Name+" repeated selection leaves unpaid admission intact");
    var expiry=now.AddSeconds(mode.Sirocco?SiroccoDungeons.Phase1Seconds:OzmaRun.Phase1Seconds);
    Check(RaidRegressionFixture.Selection(run,admission,expiry).Length==0 &&
          !RaidRegressionFixture.Failed(run) && RaidRegressionFixture.Selection(run,admission,now).SequenceEqual(selection),
        mode.Name+" expired preview denies entry without ticking the live run");

    Check(RaidAdmission.Prepare([row with {Level=99}],mode.Sirocco,now)==null &&
          RaidAdmission.Prepare([RaidRegressionFixture.Row(2)],mode.Sirocco,now)==null,
        mode.Name+" cannot start below level 100 or without a ticket");
    var locked=RaidRegressionFixture.Edit(row,root=>root["inventory_locks"]=new JsonObject{["65"]=true});
    Check(RaidAdmission.Prepare([locked],mode.Sirocco,now)==null,
        mode.Name+" locked ticket cannot authorize admission");
    var exhausted=RaidRegressionFixture.Edit(row with {StateJson=plan!},root=>
        root[mode.Sirocco?"sirocco_raid_weekly":"ozma_weekly"]=2);
    Check(RaidAdmission.Prepare([exhausted],mode.Sirocco,now.AddDays(1))==null,
        mode.Name+" weekly clear quota remains enforced on next day before reset");
}
var normal=RaidRegressionFixture.Row(10,10316036);
var hard=RaidRegressionFixture.Row(11,490018323);
var guide=RaidRegressionFixture.Row(12,10316916);
var matching=RaidRegressionFixture.Row(13,10316036);
Check(RaidAdmission.Prepare([normal,matching],true,now)?.Allows(100000231)==true &&
      RaidAdmission.Prepare([normal,hard],true,now)==null &&
      RaidAdmission.Prepare([guide,RaidRegressionFixture.Row(14,10316916)],true,now)==null &&
      RaidAdmission.Prepare([normal,normal],true,now)==null,
      "Sirocco roster must have a common eligible mode, capacity and unique stable IDs");
var ozA=RaidRegressionFixture.Row(15,490021188);
var ozB=RaidRegressionFixture.Row(16,490021190);
Check(RaidAdmission.Prepare([ozA,ozB],false,now)==null &&
      RaidAdmission.Prepare([ozB,RaidRegressionFixture.Row(17,490021190)],false,now)==null,
      "Ozma paid roster cannot mix price groups or use the single-person ticket in a larger party");

var both=RaidRegressionFixture.Row(18,490021188,490021190);
var ambiguous=RaidAdmission.Prepare([both],false,now)!;
Check(!ambiguous.Allows(100000593) && ambiguous.Allows(100000592) &&
    ambiguous.Allows(400001551) && ambiguous.Paid==0,
    "shared Ozma first room cannot select an ambiguous ticket, unique maps still available");
var normalized=CharStore.PlanRaidTicket(hard,490018323,now,out _)!;
var usedHard=RaidRegressionFixture.Edit(hard with {StateJson=normalized},root=>
{
    root["sirocco_raid_daily"]=0;
    root["sirocco_raid_weekly"]=1;
    root["sirocco_hard_clear_week"]=root["prey_week"]!.DeepClone();
});
Check(RaidAdmission.Prepare([usedHard],true,now)==null,
    "Sirocco hard weekly receipt rejects a second hard run even with unused general quota");
Check(RaidAdmission.Prepare([usedHard],true,now.AddDays(7))?.Allows(100000343)==true,
    "old hard receipt expires at a real later weekly bucket");

RaidRegressionFixture.TimerContracts(now,Check);
RaidRegressionPackets.Run(Check);
Console.WriteLine($"Native raid admission: {checks} assertions passed (actual pure ticket/admission/selection/timer and bounded synthetic wire handlers; no database or client).");
