using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using FreshRoot;
using MySqlConnector;

internal static class ServiceRepairCases
{
    private sealed class HighestRandom:Random
    {
        public override int Next(int maxValue)=>maxValue-1;
        public override int Next(int minValue,int maxValue)=>maxValue-1;
    }
    internal static void Rules(Action<bool,string> check)
    {
        UpstreamFollowupCases.Rules(check);
        FreeDuelCases.Rules(check);
        var row=new CharRow(17,"synthetic",0,"Role",100,0,"{}");
        var s=new GameSession{Selected=row,Phase="Town",Town=38,Area=1,X=450,Y=235};
        var start=Convert.FromHexString("C201EB00026E00030000000000");
        var motion=SeriaDoorMotion.Read(s,start,1000);
        check(motion!=null && !motion.Reached(s,1500) && motion.Reached(s,2000),"held-down start reaches the Seria portal without a key-up packet");
        check(!motion!.Reached(s,6000),"a stale movement cannot cause a later unsolicited town transition");
        check(!motion.Reached(s,1557) && motion.Reached(s,1558) && motion.WaitMilliseconds(s,1500)==58,
            "captured S100 vertical walk wakes at the doorway deadline instead of the next half-second poll");
        s.Y=269;
        var shortWalk=SeriaDoorMotion.Read(s,Convert.FromHexString("C2010D01026E00030000000000"),1000)!;
        check(!shortWalk.Reached(s,1351) && shortWalk.Reached(s,1352),
            "the repeated y269 doorway walk uses the same 165px/s scale as the observed street samples");
        s.Y=235;
        check(SeriaDoorMotion.Read(s,Convert.FromHexString("8D017301056E00000000000000"),2000)==null,"native key-up cancels held doorway prediction");
        var up=(byte[])start.Clone();up[4]=8;
        check(SeriaDoorMotion.Read(s,up,1000)==null,"walking upwards cannot activate the bottom portal");
        s.Area=0;check(SeriaDoorMotion.Read(s,start,1000)==null,"door prediction never runs in a public street");s.Area=1;
        s.X=900;check(!motion.Reached(s,2000),"moving outside the doorway corridor invalidates a prior held key");
        var dock=Convert.FromHexString("FEFFFFFFFE00000000");
        check(TownTransition.IsUnselectedDockExit(dock) && !TownTransition.IsUnselectedDockExit(dock[..8]),"dock placeholder is recognized only with its complete zero-coordinate shape");
        var ordinary=(byte[])dock.Clone();ordinary[5]=1;
        check(!TownTransition.IsUnselectedDockExit(ordinary),"a nonzero destination is not mistaken for the dock placeholder");
        var shop=ExpertShop.Read(Convert.FromHexString("00010000000101000000F0003501FFFF"));
        check(shop is {Kind:0,Grade:1,Fee:1,X:240,Y:309},"captured disassembler open request retains its actual grade, fee and coordinates");
        check((shop! with{Town=40,Area=1}).Notice(17).SequenceEqual(Convert.FromHexString("00110001000000012800000001000000F00035010100000000")),
            "native N525 create-machine fixture includes raw rank and two four-byte scene identifiers");
        check(shop.Enter(300).SequenceEqual(Convert.FromHexString("010001010000002C010000")),
            "native ACK591 mode-zero fixture retains grade, fee and durability");
        check(ExpertShop.Read(new byte[16])==null && ExpertShop.Read(new byte[3])==null,"malformed shop requests reach rejection rather than a permanent modal wait");
        var blank=AltarRewardPlan.Draw(false,50,new HighestRandom(),(_,_)=>0);
        check(blank.Cards.Length==1 && blank.Cards[0].Item==0 && blank.Cards[0].Count>0,"all-blank altar draws retain a real gold reward so the native reward page can finish");
        var prize=blank.Packet(15);
        check(prize.Length==14 && prize[0]==15 && prize[1]==15 && prize[2]==1 && prize[^3..].SequenceEqual(new byte[3]),"altar reward wire includes the player's nonempty group and all three empty teammate groups");
        check(LoopExchange.Roll(10000,100,new HighestRandom())==100 && LoopExchange.Roll(1,100,new HighestRandom())==0,"certain and failed recycling batches preserve their exact success counts");
        check(LoopExchange.Window("daily",DateTimeOffset.Parse("2026-12-27T05:59:00+08:00"))=="20261226" &&
            LoopExchange.Window("daily",DateTimeOffset.Parse("2026-12-27T06:00:00+08:00"))=="20261227","shop daily limits switch at the game's six-o'clock boundary");
        byte[] Name(string text)=>[..BitConverter.GetBytes(CharacterRenameRequest.Codec.GetByteCount(text)),..CharacterRenameRequest.Codec.GetBytes(text)];
        byte[] request=[0,..Name("Role"),..Name("新名字"),1];
        check(CharacterRenameRequest.Read(request) is {NewName:"新名字",OldName:"Role",Index:0},"native rename parses Chinese names using the roster's encoding");
        check(CharacterRenameRequest.Read(request[..^1])==null && !CharacterRenameRequest.ValidName("有 空格"),"incomplete or invalid rename input is rejected without consuming entitlement");
        check(CharacterRenameRequest.Imported("123_旧名") && !CharacterRenameRequest.Imported("普通_名字"),"free forced rename is restricted to imported numeric-prefix characters");
        long gear=DungeonRewards.Card(60);
        var withBag=typeof(CharStore).GetMethod("WithInventory",BindingFlags.Static|BindingFlags.NonPublic)!;
        string bag=(string)withBag.Invoke(null,["{}",new List<(int Slot,long ItemId,long Count)>{(9,gear,1)}])!;
        var linked=GameServer.PickupPacket(new("角色",gear,1,"测试装备","{player} 获得了 {item}",true),0,2,row with {StateJson=bag});
        int nameSize=BinaryPrimitives.ReadInt32LittleEndian(linked.Body.AsSpan(6));
        int textAt=10+nameSize,textSize=BinaryPrimitives.ReadInt32LittleEndian(linked.Body.AsSpan(textAt));
        int linksAt=textAt+4+textSize;
        check(linked.Opcode==358 && linked.Body[linksAt]==1 && BinaryPrimitives.ReadUInt32LittleEndian(linked.Body.AsSpan(linksAt+5))==gear,
            "system pickup link uses the native one-entry 206-byte item layout and the actual item identifier");
        var plain=GameServer.PickupPacket(new("角色",gear,1,"测试装备","{player} 获得了 {item}",false),0,2,row with {StateJson=bag});
        check(plain.Opcode==118 && BinaryPrimitives.ReadUInt16LittleEndian(plain.Body.AsSpan(4))==65534,
            "plain system pickup broadcast cannot consume the player's own megaphone");
    }

    internal static async Task MySql(AppConfig cfg,CharStore store,FileLog log,string output,Action<bool,string> check)
    {
        string suffix=Guid.NewGuid().ToString("N")[..6],account="svc_"+suffix;
        store.EnsureAccount(account);
        var created=store.CreateCharacter(account,"Svc"+suffix,0,0)!;
        var role=store.SetLevel(account,created.Id,100)!;
        var game=new GameServer(cfg,store,log);
        using var memory=new MemoryStream();
        var s=new GameSession{Authed=true,Account=account,Selected=role,Roster=store.ListCharacters(account),Stream=memory,
            Phase="Town",Town=38,Area=1,X=450,Y=235,BackpackInitSent=true,GamePort=cfg.GamePort};
        ((ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(game)!).TryAdd(role.Id,s);
        var dispatch=typeof(GameServer).GetMethod("DispatchAsync",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var commit=typeof(CharStore).GetMethod("CommitCharacterState",BindingFlags.Instance|BindingFlags.NonPublic,null,[typeof(CharRow),typeof(string)],null)!;
        async Task Send(ushort opcode,byte[] bytes){memory.SetLength(0);await (Task)dispatch.Invoke(game,[memory,s,"127.0.0.1",opcode,bytes])!;}
        List<(byte Class,ushort Op,byte[] Body)> Frames()
        {
            memory.Position=0;var rows=new List<(byte,ushort,byte[])>();
            while(memory.Position<memory.Length){var frame=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();rows.Add((frame[0],BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(1)),frame[16..]));}
            return rows;
        }
        bool Ack(ushort opcode)=>Frames().Last(f=>f.Class==1 && f.Op==opcode).Body[0]==1;
        void Refresh(){s.Selected=store.FindCharacter(role.Id)!;s.Roster=store.ListCharacters(account);}
        void Seed(Action<JsonObject> edit)
        {
            Refresh();var root=JsonNode.Parse(s.Selected!.StateJson)!.AsObject();edit(root);
            s.Selected=(CharRow)commit.Invoke(store,[s.Selected,root.ToJsonString()])!;
            if(s.Selected==null)throw new InvalidOperationException("Synthetic service state was not committed");s.Roster=store.ListCharacters(account);
        }
        async Task Invoke(string method,params object[] arguments)=>await (Task)typeof(GameServer).GetMethod(method,BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(game,arguments)!;
        void Sql(string sql){using var db=new MySqlConnection(MySqlNativeStorage.Connection(cfg));db.Open();using var cmd=new MySqlCommand(sql,db);cmd.ExecuteNonQuery();}
        Seed(root=>{root["tutorial_finished"]=true;root["gold"]=10000;root["cera"]=10000;root["expert_job"]=new JsonObject{["id"]=3,["level"]=1,["exp"]=0,["machine_level"]=1,["durability"]=300};});
        await Send(590,Convert.FromHexString("00010000000101000000F0003501FFFF"));
        var opened=Frames();
        check(Ack(590) && s.ExpertShop is {Fee:1,Grade:1} && opened.Any(f=>f.Class==0 && f.Op==525) &&
            opened.FindIndex(f=>f.Op==525)<opened.FindIndex(f=>f.Class==1 && f.Op==590),
            "actual open dispatch creates the machine before releasing the native modal wait");
        await Send(591,BitConverter.GetBytes((ushort)role.Id));
        check(Ack(591) && Frames().Single(f=>f.Op==591).Body.SequenceEqual(Convert.FromHexString("010001010000002C010000")),
            "clicking one's live machine opens the native disassembly dialog with the committed durability");
        await Send(591,BitConverter.GetBytes((ushort)(role.Id+1)));check(!Ack(591),"a different machine cannot quote an unsupported paid service");
        await Send(592,[]);check(s.ExpertShop==null && Frames() is [{Class:0,Op:526}] &&
            Frames()[0].Body.SequenceEqual(BitConverter.GetBytes((ushort)role.Id)),
            "native close removes the machine object without an unsolicited command ACK");
        await Send(591,BitConverter.GetBytes((ushort)role.Id));check(!Ack(591),"a closed machine cannot reopen a stale service dialog");
        await Send(590,[1]);check(!Ack(590) && s.ExpertShop==null,"bad disassembler request receives a failure ACK and leaves no modal service state");
        var location=(s.Town,s.Area,s.X,s.Y);await Send(36,Convert.FromHexString("FEFFFFFFFE00000000"));
        check(!Ack(36) && location==(s.Town,s.Area,s.X,s.Y) && s.Selected!=null,"dock placeholder rejection preserves the authenticated scene and connection");
        s.SeriaMotion=SeriaDoorMotion.Read(s,Convert.FromHexString("C201EB00026E00030000000000"),Environment.TickCount64-2000);
        await Invoke("CheckHeldSeriaDoorAsync",memory,s);
        check(s.Town==38 && s.Area==0 && s.SeriaMotion==null && Frames().Any(f=>f.Op==23),"held-down key reaches the real server transition without a release packet");

        // Exercise real card consumption, rename failure rollback and selector projection.
        var added=store.AddInventoryItem(account,role.Id,2660698,1);Refresh();
        await Send(501,BitConverter.GetBytes((ushort)added.Slot));
        check(Ack(501) && CharacterRenameRequest.State(s.Selected!).Source==2660698 && !CharStore.GetInventory(s.Selected!).Any(i=>i.ItemId==2660698),"rename activation atomically consumes one card and saves its pending entitlement");
        var pending=Packets.Roster(s.Roster);int nameBytes=BinaryPrimitives.ReadInt32LittleEndian(pending.AsSpan(17));
        check(pending[21+nameBytes]==1 && pending[22+nameBytes]==0,"N2 exposes pending bag-card rename in the native selector flags");
        byte[] Name(string text)=>[..BitConverter.GetBytes(CharacterRenameRequest.Codec.GetByteCount(text)),..CharacterRenameRequest.Codec.GetBytes(text)];
        string old=s.Selected!.Name,denied="No"+suffix,newName="New"+suffix;
        s.Selected=null;s.Phase="CharacterList";
        string constraint="deny_rename_"+suffix;
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{constraint}` CHECK (character_id<>{role.Id} OR character_name<>'{denied}')");
        try
        {
            await Send(135,[0,..Name(old),..Name(denied),1]);
            check(!Ack(135) && store.FindCharacter(role.Id)!.Name==old && CharacterRenameRequest.State(store.FindCharacter(role.Id)!).Source==2660698,"a real database rename rejection retains the original name and paid entitlement");
        }
        finally{Sql($"ALTER TABLE cn100_characters DROP CHECK `{constraint}`");}
        byte[] rename=[0,..Name(old),..Name(newName),1];await Send(135,rename);
        check(Ack(135) && store.FindCharacter(role.Id)!.Name==newName && CharacterRenameRequest.State(store.FindCharacter(role.Id)!).Source==0,"selector rename commits the name and consumes entitlement together");
        await Send(135,rename);check(Ack(135) && store.FindCharacter(role.Id)!.Name==newName,"replayed successful rename acknowledges the original result without another mutation");
        check(!store.IsCharacterNameAvailable(old),"the previous name remains reserved after successful rename");
        Refresh();s.Phase="Town";
        check(store.ActivateCharacterRename(s.Selected!,null,8800,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==null,"the rename cooldown prevents purchasing another entitlement immediately");

        // Configurations and account limits use the actual temporary MySQL store.
        var initial=store.OperatingRules(true);
        var rule=new PickupRule(1,true,3037,0,1,7,[new(3033,1)],true,false,"无色小晶块","{player} 获得 {item} ×{count}");
        var offer=new LoopOffer(17,0,true,"合成测试","测试",ushort.MaxValue,[new("item",3037,2)],new(10,3,[new(3033,1)]),10000,"daily",3,false);
        var config=store.SaveOperatingRules(new(initial.Revision,[rule],[offer]));
        check(config.Offers.Single().Version>0 && new CharStore(cfg,log,output).OperatingRules(true).Revision==config.Revision,"operating configuration and quote versions survive a fresh MySQL store");
        bool conflict=false;try{store.SaveOperatingRules(new(initial.Revision,[],[]));}catch(InvalidDataException){conflict=true;}
        check(conflict,"stale GM configuration revisions cannot overwrite newer rules");
        store.AddInventoryItem(account,role.Id,3037,20);Refresh();var before=s.Selected!;
        var exchange=store.ExchangeLoop(before,17,config.Offers[0].Version,2,"synthetic-exchange",2,DateTimeOffset.UtcNow);
        check(exchange.Row!=null && CharStore.GetGold(exchange.Row)==CharStore.GetGold(before)+20 && CharStore.GetCera(exchange.Row)==CharStore.GetCera(before)+6 &&
            CharStore.GetInventory(exchange.Row).Where(i=>i.ItemId==3037).Sum(i=>i.Count)==16,"shop exchange atomically consumes materials and grants wallet and item rewards");
        var replayed=store.ExchangeLoop(exchange.Row!,17,config.Offers[0].Version,2,"synthetic-exchange",2,DateTimeOffset.UtcNow);
        check(replayed.Result is {Replayed:true} && replayed.Row==exchange.Row,"same exchange receipt cannot deduct or award twice");
        var limited=store.ExchangeLoop(exchange.Row!,17,config.Offers[0].Version,2,"over-daily-limit",2,DateTimeOffset.UtcNow);
        check(limited.Row==null && store.FindCharacter(role.Id)==exchange.Row,"account limit rejects the whole exchange before consuming materials");
        var recipe=new LoopOffer(18,0,true,"概率回收","测试",ushort.MaxValue,[new("item",3037,1),new("item",3033,1)],new(0,9,[]),5000,"none",0,true);
        config=store.SaveOperatingRules(config with {Offers=[config.Offers[0],recipe]});
        Refresh();before=s.Selected!;
        var stale=store.ExchangeLoop(before,17,config.Offers[0].Version-1,1,"stale-quote",1,DateTimeOffset.UtcNow);
        check(stale.Row==null && store.FindCharacter(role.Id)==before,"changed shop quotes cannot charge the new price through an old listing");
        var failed=store.ExchangeLoop(before,18,config.Offers.Single(o=>o.Id==18).Version,1,"failed-recipe",0,DateTimeOffset.UtcNow);
        check(failed.Row!=null && failed.Result!.Successes==0 && CharStore.GetCera(failed.Row)==CharStore.GetCera(before) &&
            CharStore.GetInventory(failed.Row).Where(i=>i.ItemId==3037).Sum(i=>i.Count)==15 &&
            CharStore.GetInventory(failed.Row).Where(i=>i.ItemId==3033).Sum(i=>i.Count)==1,"unsuccessful probabilistic recycling consumes every recipe input exactly once and gives no reward");

        Refresh();before=s.Selected!;string pickup="pickup:synthetic:"+suffix;
        var picked=store.GrantDungeonLoot(before,pickup,[(3037,1)],pickupDungeon:1)!;
        check(picked!=null && CharStore.GetCera(picked)==CharStore.GetCera(before)+7 && picked.StateJson.Contains(CharStore.OperatingMailQueue),"actual pickup commit also persists its extra points and reward-mail outbox");
        var pickupReplay=store.GrantDungeonLoot(picked!,pickup,[(3037,1)],pickupDungeon:1);
        check(pickupReplay==picked,"repeated pickup receipt cannot create a second bonus or announcement");
        Refresh();await Invoke("DeliverOperatingMailAsync",s);
        byte[] delivered=store.ReadNativeDocument("auction-mailbox")!;
        check(!s.Selected!.StateJson.Contains(CharStore.OperatingMailQueue) && delivered.Length>0,"saved pickup mail is delivered and confirmed through the native mailbox owner");
        await Invoke("DeliverOperatingMailAsync",s);
        check(store.ReadNativeDocument("auction-mailbox")!.SequenceEqual(delivered),"repeated outbox delivery preserves the exact mailbox without duplicated attachments");
        await Invoke("PublishPickupAnnouncementsAsync",memory,s);
        check(!s.Selected!.StateJson.Contains("pending_pickup_announcements"),"pickup announcement completion is independent of the already committed asset reward");

        // Native altar ranking/reward packets and delayed return, not a generic card screen.
        Refresh();s.Phase="Dungeon";s.DungeonId=11006;s.DungeonEnteredAt=DateTimeOffset.UtcNow.AddMinutes(-1);
        var altar=new BloodAltar(role.Id,11006){Loaded=true,WeightedKills=50};
        typeof(BloodAltar).GetProperty("Round",BindingFlags.NonPublic|BindingFlags.Instance)!.SetValue(altar,altar.MaxRounds);
        s.Altar=altar;s.MapId=altar.Map;memory.SetLength(0);int goldBefore=CharStore.GetGold(s.Selected!);
        await Invoke("FinishAltarAsync",memory,s,Array.Empty<byte>());
        check(s.SettlementPublished && altar.Prizes!=null && CharStore.GetGold(s.Selected!)==goldBefore+altar.Prizes.Reward.Gold &&
            Frames().Any(f=>f.Class==0&&f.Op==208) && !Frames().Any(f=>f.Op==261),"altar clear commits rewards before publishing ranking and does not immediately eject the player");
        string settled=store.FindCharacter(role.Id)!.StateJson;await Invoke("FinishAltarAsync",memory,s,Array.Empty<byte>());
        check(store.FindCharacter(role.Id)!.StateJson==settled,"repeated altar settlement cannot award the clear twice");
        memory.SetLength(0);await Invoke("PublishAltarResultAsync",memory,s,altar.CompletedAt+8000L);
        check(Frames().Count(f=>f.Op==209)==1 && Frames().Single(f=>f.Op==209).Body[2]>0,"native altar reward page receives a nonempty own reward group after ranking");
        await Invoke("PublishAltarResultAsync",memory,s,altar.CompletedAt+9000L);check(Frames().Count(f=>f.Op==209)==1,"timer retries do not republish the altar prize page");
        await Invoke("PublishAltarResultAsync",memory,s,altar.CompletedAt+22000L);check(Frames().Count(f=>f.Op==261)==1,"altar returns to town only after the reward presentation window");

        Refresh();s.Phase="Town";s.Altar=null!;before=s.Selected!;
        long quote=config.Offers.Single(o=>o.Id==17).Version;
        constraint="deny_exchange_"+suffix;
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{constraint}` CHECK (character_id<>{role.Id} OR LOCATE('rollback-probe',snapshot_json)=0)");
        try
        {
            var rejected=store.ExchangeLoop(before,17,quote,1,"rollback-probe",1,DateTimeOffset.UtcNow);
            check(rejected.Row==null && new CharStore(cfg,log,output).FindCharacter(role.Id)!.StateJson==before.StateJson,
                "real database exchange failure rolls back materials, balances, output items and receipts");
        }
        finally{Sql($"ALTER TABLE cn100_characters DROP CHECK `{constraint}`");}
        var recovered=store.ExchangeLoop(before,17,quote,1,"rollback-probe",1,DateTimeOffset.UtcNow);
        check(recovered.Row!=null && CharStore.GetCera(recovered.Row)==CharStore.GetCera(before)+3,
            "same exchange retries successfully after database recovery without a prematurely consumed limit");
        var alt=store.CreateCharacter(account,"Alt"+suffix,0,1)!;
        store.AddInventoryItem(account,alt.Id,3037,2);alt=store.FindCharacter(alt.Id)!;
        var sharedLimit=store.ExchangeLoop(alt,17,quote,1,"other-character-limit",1,DateTimeOffset.UtcNow);
        check(sharedLimit.Row==null && store.FindCharacter(alt.Id)==alt,"daily purchase limits are shared by different characters on the same account");

        Refresh();before=s.Selected!;constraint="deny_pickup_"+suffix;
        Sql($"ALTER TABLE cn100_characters ADD CONSTRAINT `{constraint}` CHECK (character_id<>{role.Id} OR LOCATE('pickup:denied',snapshot_json)=0)");
        try
        {
            var rejected=store.GrantDungeonLoot(before,"pickup:denied",[(3037,1)],pickupDungeon:1);
            check(rejected==null && new CharStore(cfg,log,output).FindCharacter(role.Id)!.StateJson==before.StateJson,
                "pickup database failure also rolls back bonus points, announcement and mail intents");
        }
        finally{Sql($"ALTER TABLE cn100_characters DROP CHECK `{constraint}`");}
        var restoredPickup=store.GrantDungeonLoot(before,"pickup:denied",[(3037,1)],pickupDungeon:1);
        check(restoredPickup!=null && CharStore.GetCera(restoredPickup)==CharStore.GetCera(before)+7,"retry after failed pickup commits exactly one bonus");

        var imported=store.CreateCharacter(account,"123_"+suffix,0,2)!;
        bool forced=store.RenameCharacter(account,store.ListCharacters(account),new(2,imported.Name,"Imp"+suffix,2),DateTimeOffset.UtcNow.ToUnixTimeSeconds(),out _);
        check(forced && store.FindCharacter(imported.Id)!.Name=="Imp"+suffix,"an imported numeric-prefix character can use native forced rename without a card");
        alt=store.FindCharacter(alt.Id)!;int cashBefore=CharStore.GetCera(alt);
        var purchased=store.ActivateCharacterRename(alt,null,8800,DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        check(purchased!=null && CharacterRenameRequest.State(purchased).Source==2682290 && CharStore.GetCera(purchased)==cashBefore-8800,
            "purchased rename saves its entitlement and account-wide point deduction together");
        check(store.ActivateCharacterRename(purchased!,null,8800,DateTimeOffset.UtcNow.ToUnixTimeSeconds())==null &&
            CharStore.GetCera(store.FindCharacter(alt.Id)!)==cashBefore-8800,"pending rename cannot be purchased or charged twice");

        // A removed identifier must not reuse its old quote version on re-listing.
        var oldOffer=config.Offers.Single(o=>o.Id==17);
        config=store.SaveOperatingRules(config with {Offers=config.Offers.Where(o=>o.Id!=17).ToArray()});
        config=store.SaveOperatingRules(config with {Offers=[..config.Offers,oldOffer]});
        check(config.Offers.Single(o=>o.Id==17).Version>oldOffer.Version,"removing and re-listing an offer cannot revive an old price quote");
        var reopened=new CharStore(cfg,log,output);
        check(reopened.FindCharacter(role.Id)!.Name==newName && reopened.FindCharacter(role.Id)!.StateJson==store.FindCharacter(role.Id)!.StateJson,"rename, rewards and receipts survive a fresh MySQL snapshot load");
        before=store.FindCharacter(role.Id)!;
        long recipeQuote=config.Offers.Single(o=>o.Id==18).Version;
        var racers=await Task.WhenAll(Task.Run(()=>store.ExchangeLoop(before,18,recipeQuote,1,"concurrent-left",1,DateTimeOffset.UtcNow)),
            Task.Run(()=>reopened.ExchangeLoop(before,18,recipeQuote,1,"concurrent-right",1,DateTimeOffset.UtcNow)));
        var winner=new CharStore(cfg,log,output).FindCharacter(role.Id)!;
        check(racers.Count(r=>r.Row!=null)==1 && CharStore.GetCera(winner)==CharStore.GetCera(before)+9,
            "independent concurrent store instances commit only one competing exchange and one reward");
    }
}
