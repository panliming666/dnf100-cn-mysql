using System.Reflection;
using System.Text.Json;
using FreshRoot;
using MySqlConnector;

internal static class GuildFollowupCases
{
    internal static void Run(AppConfig cfg,CharStore store,FileLog log,string output,Action<bool,string> check)
    {
        string suffix=Guid.NewGuid().ToString("N")[..6],account="guild_"+suffix;
        store.EnsureAccount(account);
        var a=store.CreateCharacter(account,"Ga"+suffix,0,0)!;store.SetLevel(account,a.Id,100);
        var b=store.CreateCharacter(account,"Gb"+suffix,0,1)!;store.SetLevel(account,b.Id,100);
        CharRow Read(int id)=>store.FindCharacter(id)!;
        a=store.SetGold(account,a.Id,1000000)!;
        var created=store.GuildDo(a,GuildAction.Create,DateTimeOffset.UtcNow,"G"+suffix);
        check(created.Ok,"synthetic guild is created using the original gold transaction");a=Read(a.Id);
        check(store.GuildDo(Read(b.Id),GuildAction.Join,DateTimeOffset.UtcNow,"G"+suffix).Ok,"the fixture joins a second real character");
        GuildView View()=>store.GuildFor(Read(a.Id),DateTimeOffset.UtcNow)!;
        var grade=store.GuildGrade(a,"grade-1","set-vice",2,null,null,b.Id);
        check(grade.Ok && GuildExtensionRules.Grade(View().Group,b.Id)==2,"member grade persists instead of remaining hardcoded as ordinary member");
        var vice=Read(b.Id);
        var deny=store.GuildGrade(vice,"grade-denied","edit-permissions",4,0,null);
        check(!deny.Ok && GuildExtensionRules.Permissions(View().Group,4)!=0,"a vice-master cannot rewrite the master's position permissions");
        check(store.GuildApplications(vice)!=null,"vice-master approval permission reaches the existing application list path");
        var name=store.GuildGrade(a,"label-1","rename-grade",2,null,"副团长");
        check(name.Ok && new CharStore(cfg,log,output).GuildFor(a,DateTimeOffset.UtcNow)!.Group.Extension.GradeNames[2]=="副团长","grade labels survive a new MySQL store");
        var seed=store.ChangeGuild(a,"fixture","funds",(g,book,row)=>(g with{Funds=1000000,Crystals=1000,Tier=1,Xp=2000000},row,"fixture",0));
        check(seed.Ok,"independent guild facility fixture is committed");
        var first=store.GuildFacilityAction(a,"upgrade-1","npc60",400001060,1,0);
        int paid=View().Group.Funds;
        var replay=store.GuildFacilityAction(a,"upgrade-1","npc60",400001060,1,0);
        check(first.Ok && replay is {Ok:true,Replayed:true} && View().Group.Funds==paid,"replayed facility upgrade cannot charge public funds twice");
        check(!store.GuildFacilityAction(a,"upgrade-1","npc61",400001061,1,0).Ok,"a reused request ID with different input is rejected");
        string stamp=store.GuildStamp(View().Group);
        using(var edit=JsonDocument.Parse(JsonSerializer.Serialize(new{guild=View().Group.Id,stamp,action="hurry",npc=400001060})))store.EditGuildManagement(edit.RootElement,"hurry-test");
        check(View().Group.Extension.Facilities[400001060] is {Level:2,Upgrade:0},"GM finishing an upgrade advances only its chosen facility");
        check(View().Group.Tier==2,"guardian completion and the persisted guild class advance together");
        bool stale=false;try{using var edit=JsonDocument.Parse(JsonSerializer.Serialize(new{guild=View().Group.Id,stamp,action="hurry",npc=0}));store.EditGuildManagement(edit.RootElement,"stale-test");}catch(InvalidDataException){stale=true;}
        check(stale,"an old GM page cannot overwrite a newer guild mutation");
        var circle=store.GuildCircleAction(a,"circle-1","create",0,1,"一组","","",0,false);
        check(circle.Ok && store.GuildCircleAction(vice,"circle-2","join",(uint)circle.Value,7,"","","",0,false).Ok,"small-group creation and joining persist guild membership");
        check(!store.GuildCircleAction(a,"circle-leader-leave","leave",(uint)circle.Value,8,"","","",0,false).Ok,
            "a group leader must appoint a successor before leaving other members behind");
        check(GuildExtensionPackets.Circles(View(),1).Length==1320 && GuildExtensionPackets.CircleMembers(View(),1).Length==12004,
            "native small-group snapshots retain their fixed array sizes");
        check(GuildExtensionPackets.Facilities(View().Group).Length==128 && GuildExtensionPackets.Benefits(View().Group,a.Id,0).Length==1080,
            "native guild facilities and benefit snapshots have complete fixed-size layouts");
        check(GuildExtensionPackets.CircleChanged(View().Group.Extension.Circles[(uint)circle.Value],View(),1,1).Length==136&&
            GuildExtensionPackets.CircleMemberChanged((uint)circle.Value,a.Id,View(),1,7).Length==45,
            "native group deltas carry complete group and membership rows for live create or removal");
        var common=store.GuildBenefitAction(Read(a.Id),"common-buff","buy",3,400001062,3001);
        check(common.Ok&&store.GuildCraftFailure(Read(a.Id),3,50000)==49000,"purchased public reinforcement benefit reaches the authoritative probability calculation");
        store.AddInventoryItem(account,a.Id,GuildCN.Coin,600);a=Read(a.Id);
        check(store.GuildBenefitAction(a,"private-buff","buy",3,400001062,3002).Ok&&store.GuildCraftFailure(Read(a.Id),3,50000)==48000,
            "one public and one personal crafting benefit add their actual percentage points");
        a=Read(a.Id);var craft=store.GuildBenefitAction(a,"teranium-first","craft",4,400001061,2001);
        check(craft.Ok&&store.GuildBenefitAction(Read(a.Id),"teranium-cancel","cancel",5,400001061,2001).Ok&&
            !store.GuildBenefitAction(Read(a.Id),"teranium-again","craft-again",4,400001061,2001).Ok,
            "canceling production preserves its weekly personal limit instead of allowing repeated starts");
        a=Read(a.Id);
        check(!store.GuildBenefitAction(a,"uncontracted-engineer","buy",3,400001067,8001).Ok,
            "an expired or missing specialist contract rejects a paid benefit before charging funds");
        var added=store.AddInventoryItem(account,a.Id,490003266,1);a=Read(a.Id);
        var given=store.GuildEnvelopeAction(a,"gift-1","give",true,490003266,5);a=Read(a.Id);
        check(given.Ok && !CharStore.GetInventory(a).Any(i=>i.ItemId==490003266),"giving a guild envelope consumes its owned item in the guild transaction");
        var claimed=store.GuildEnvelopeAction(a,"take-1","claim",false,(uint)given.Value);a=Read(a.Id);
        int balance=CharStore.GetCera(a);
        var repeated=store.GuildEnvelopeAction(a,"take-1","claim",false,(uint)given.Value);
        check(claimed.Ok && repeated is {Ok:true,Replayed:true} && CharStore.GetCera(Read(a.Id))==balance,"red-envelope claim and repeat share one durable account-wallet credit");
        check(!store.GuildEnvelopeAction(Read(b.Id),"take-alt","claim-alt",false,(uint)given.Value).Ok,"an alternate character cannot take the same account's envelope twice");
        var fresh=new CharStore(cfg,log,output);
        check(fresh.GuildFor(Read(a.Id),DateTimeOffset.UtcNow)!.Group.Extension.Envelopes.Single().Takes.Length==1,
            "envelope consumption, distribution receipt and guild state survive restart together");
        check(GuildExtensionPackets.Ranking(View(),1,DateTimeOffset.UtcNow).Length==117,"ranking scores use the native 117-byte float projection");
        string constraint="deny_guild_"+suffix;
        void Sql(string sql){using var db=new MySqlConnection(MySqlNativeStorage.Connection(cfg));db.Open();using var command=new MySqlCommand(sql,db);command.ExecuteNonQuery();}
        int beforeFunds=View().Group.Funds;
        Sql($"ALTER TABLE cn100_world ADD CONSTRAINT `{constraint}` CHECK (LOCATE('rollback-guild',globals_json)=0)");
        try
        {
            var rejected=store.ChangeGuild(Read(a.Id),"rollback-guild","deduct",(g,book,row)=>(g with{Funds=g.Funds-25},row,"test",0));
            check(!rejected.Ok&&View().Group.Funds==beforeFunds&&new CharStore(cfg,log,output).GuildFor(Read(a.Id),DateTimeOffset.UtcNow)!.Group.Funds==beforeFunds,
                "a real guild database rejection rolls back both public funds and the durable receipt");
        }
        finally{Sql($"ALTER TABLE cn100_world DROP CHECK `{constraint}`");}
        check(store.ChangeGuild(Read(a.Id),"rollback-guild","deduct",(g,book,row)=>(g with{Funds=g.Funds-25},row,"test",0)).Ok&&View().Group.Funds==beforeFunds-25,
            "the same guild request succeeds once after database recovery");
        using(var edit=JsonDocument.Parse(JsonSerializer.Serialize(new{guild=View().Group.Id,stamp=store.GuildStamp(View().Group),action="contribution",character=b.Id,weekly=10,monthly=15,total=20})))
        {store.EditGuildManagement(edit.RootElement,"gm-repeat");store.EditGuildManagement(edit.RootElement,"gm-repeat");}
        check(View().Members.Single(m=>m.Row.Id==b.Id).Member.Total==20,"GM replay returns its durable receipt even though its original page stamp is now old");
        var left=new CharStore(cfg,log,output);var right=new CharStore(cfg,log,output);var expected=left.FindCharacter(a.Id)!;
        int fundsBeforeRace=left.GuildFor(expected,DateTimeOffset.UtcNow)!.Group.Funds;
        var raced=Task.WhenAll(Task.Run(()=>left.ChangeGuild(expected,"race-left","race",(g,book,row)=>(g with{Funds=g.Funds-40},row,"race",0))),
            Task.Run(()=>right.ChangeGuild(expected,"race-right","race",(g,book,row)=>(g with{Funds=g.Funds-40},row,"race",0)))).GetAwaiter().GetResult();
        check(raced.Count(r=>r.Ok)==1&&new CharStore(cfg,log,output).GuildFor(expected,DateTimeOffset.UtcNow)!.Group.Funds==fundsBeforeRace-40,
            "independent competing guild snapshots commit one funds deduction and reject the stale revision");
    }
}
