using System.Collections.Concurrent;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FreshRoot;
using MySqlConnector;

internal static class StoryTrainMySql
{
    private const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic;
    private sealed record Frame(byte Class,ushort Op,byte[] Body);
    internal static void Run(Action<bool,string> check)
    {
        // Explicit and disposable only. Never initialize or reset an existing
        // schema. Credentials are provided by the isolated job, not this test.
        if(string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("CN100_MYSQL_CONNECTION")))
            throw new InvalidOperationException("Explicit disposable CN100_MYSQL_CONNECTION is required.");
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var cfg=new AppConfig();
        string connection=MySqlNativeStorage.Connection(cfg);
        var db=new MySqlConnectionStringBuilder(connection);
        if(db.Server!="127.0.0.1" || db.Port!=33360 ||
            !Regex.IsMatch(db.Database,@"^dnf100_audit_\d{8}_\d{6}$") ||
            string.IsNullOrWhiteSpace(db.UserID) || db.UserID.Equals("root",StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrEmpty(db.Password))
            throw new InvalidOperationException("Only a dedicated local audit schema and non-root account are allowed.");
        using(var preflight=new MySqlConnection(connection))
        {
            preflight.Open();
            using var version=new MySqlCommand("SELECT VERSION()",preflight);
            if(!Regex.IsMatch(Convert.ToString(version.ExecuteScalar())??"", @"^8\.4\.13(?:$|[-+ ])"))
                throw new InvalidOperationException("This integration requires MySQL 8.4.13.");
            using var empty=new MySqlCommand("SELECT COUNT(*) FROM information_schema.tables WHERE table_schema=DATABASE()",preflight);
            if(Convert.ToInt64(empty.ExecuteScalar())!=0)
                throw new InvalidOperationException("The audit schema must be newly created and empty.");
        }
        string folder=Path.GetFullPath(Path.Combine("artifacts","story-train-mysql",db.Database));
        Directory.CreateDirectory(folder);
        var log=new FileLog(folder);
        CharStore.InitializeMySql(cfg);
        var store=new CharStore(cfg,log,folder);
        check(store.Backend=="mysql"&&store.Counts()==(0,0)&&!GmPanelRates.FreeFatigue,
            "independent empty MySQL world and ordinary fatigue policy");
        const string account="train_story_audit";
        if(!store.CreateAccount(account,"synthetic-train-story-audit"))throw new InvalidOperationException("Fixture account creation failed.");
        var row=store.CreateCharacter(account,"列车审计",0,0,0)!;
        row=store.SetLevel(account,row.Id,73)!;
        row=store.SetTutorialFinished(account,row.Id)!;
        row=store.SetFatigue(account,row.Id,156)!;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        // Seed only the actual prerequisite receipts and accepted task.
        // This does not simulate or complete the target quest.
        root["completed_quests"]=new JsonArray(3554,3580);
        root["accepted_quests"]=new JsonArray(3581);
        var commit=typeof(CharStore).GetMethod("CommitCharacterState",Flags,null,[typeof(CharRow),typeof(string)],null)!;
        row=(CharRow)commit.Invoke(store,[row,root.ToJsonString()])!;
        check(QuestCatalog.RequirementsMet(row,StoryTrainContracts.Quest) &&
            CharStore.GetAcceptedQuests(row).Contains(StoryTrainContracts.Quest) &&
            !CharStore.GetCompletedQuests(row).Contains(StoryTrainContracts.Quest) &&
            EpicQuests.HuntRemaining(row,StoryTrainContracts.Quest)==1,
            "real synthetic level-73 role satisfies original gate and owns uncompleted one-target hunt");
        var game=new GameServer(cfg,store,log);
        var online=(ConcurrentDictionary<int,GameSession>)typeof(GameServer).GetField("_online",Flags)!.GetValue(game)!;
        using var memory=new MemoryStream();
        var player=new GameSession{Authed=true,Account=account,Selected=row,
            Roster=store.ListCharacters(account),AcceptedQuests=CharStore.GetAcceptedQuests(row),
            Stream=memory,Phase="Town",Town=9,Area=1,GamePort=10019};
        online[row.Id]=player;
        var dispatch=typeof(GameServer).GetMethod("DispatchCoreAsync",Flags)!;
        List<Frame> Send(ushort op,byte[] body)
        {
            memory.SetLength(0);memory.Position=0;
            ((Task)dispatch.Invoke(game,[memory,player,"synthetic-train-story",op,body,null,null])!).GetAwaiter().GetResult();
            memory.Position=0;
            var frames=new List<Frame>();
            while(memory.Position<memory.Length)
            {
                var raw=Wire.ReadServerFrameAsync(memory,CancellationToken.None).GetAwaiter().GetResult();
                frames.Add(new(raw[0],BitConverter.ToUInt16(raw,1),raw[16..]));
            }
            return frames;
        }
        bool Reply(List<Frame> frames,ushort op)=>frames.Count(f=>f.Class==1&&f.Op==op&&f.Body[0]==1)==1;
        bool Has(List<Frame> frames,ushort op)=>frames.Any(f=>f.Class==0&&f.Op==op);
        byte[] Death(uint actor){var request=new byte[38];BitConverter.GetBytes(actor).CopyTo(request,0);return request;}
        CharRow Saved()=>store.FindCharacter(row.Id)!;
        void Load()
        {
            var loaded=Send(37,[]);
            check(Reply(loaded,37)&&Has(loaded,30)&&player.Phase=="Dungeon",
                "actual C37 acknowledges native room "+player.MapId);
        }
        void Move(byte x,byte y,bool layer,uint target)
        {
            var request=new byte[64];request[0]=x;request[1]=y;request[10]=(byte)(layer?1:0);
            var sent=Send(45,request);
            check(Reply(sent,45)&&Has(sent,29)&&player.MapId==target&&player.Phase=="DungeonSelect",
                "actual C45 enters native map "+target);
            if(target==StoryTrainContracts.Ending)
            {
                var packet=sent.Single(f=>f.Class==0&&f.Op==29).Body;
                check(packet.Length>=23&&packet[2]==1&&packet[13]==1&&
                    BitConverter.ToUInt32(packet,14)==target,
                    "real transition sends full ending-layer map rather than a base-room rebuild");
            }
            Load();
        }

        var entry=new byte[25];BitConverter.GetBytes(StoryTrainContracts.Dungeon).CopyTo(entry,0);
        var opened=Send(16,entry);
        check(Reply(opened,16)&&Has(opened,28)&&Has(opened,29)&&player.MapId==70072&&
            player.ActiveDungeonRoute is {Quest:3581,Boss:70078,Maze:0}&&
            CharStore.GetFatigue(Saved())==155,
            "real C16 selects original maze from the normal native gate and charges original entry once");
        Load();
        Move(0,0,true,70073);
        Move(0,0,true,70072);
        foreach(var (x,map) in new (byte,uint)[]{(1,70074),(2,70075),(3,70076)})
        {
            Move(x,0,false,map);
            foreach(var actor in Packets.BaseRoomMonsters(map).Where(m=>!Packets.IsExtendedFriend(map,m.Item1)&&m.Item5!=1))
            {
                var death=Send(39,Death(actor.Item1));
                check(Has(death,38)&&player.KilledByMap.TryGetValue(map,out var dead)&&dead.Contains(actor.Item1)&&
                    !player.SettlementStarted&&!Has(death,31),
                    "actual intermediate enemy "+actor.Item1+" dies without terminal result");
            }
        }
        Move(4,0,false,StoryTrainContracts.Opening);
        var opening=Send(39,Death(StoryTrainContracts.OpeningActor));
        check(Has(opening,38)&&GameServer.StoryRoomCleared(player,StoryTrainContracts.Opening)&&
            !player.SettlementStarted&&!Has(opening,31),
            "actual base boss removal is not terminal settlement");
        var beforeEarly=Saved();var early=Send(46,new byte[16]);
        check(!Has(early,34)&&!Has(early,35)&&!player.SettlementPublished&&Saved()==beforeEarly&&
            JsonNode.Parse(Saved().StateJson)!["story_clear_entry"]==null,
            "actual premature C46 cannot persist or publish a clear in base room");
        Move(4,0,true,StoryTrainContracts.Ending);
        var beforeWrong=Saved();var wrong=Send(39,Death(StoryTrainContracts.OpeningActor));
        check(!Has(wrong,31)&&!player.SettlementStarted&&Saved()==beforeWrong&&
            !GameServer.StoryRoomCleared(player,StoryTrainContracts.Ending),
            "previous room actor cannot settle the actual ending layer");
        var priorExp=CharStore.GetExp(player.Selected!);
        int drops=player.GroundDrops.Count;uint remaining=EpicQuests.HuntRemaining(player.Selected,StoryTrainContracts.Quest);
        var scene=Send(39,Death(StoryTrainContracts.SceneActor));
        check(!Has(scene,31)&&!player.SettlementStarted&&
            CharStore.GetExp(player.Selected!)==priorExp&&player.GroundDrops.Count==drops&&
            EpicQuests.HuntRemaining(player.Selected,StoryTrainContracts.Quest)==remaining,
            "original scene actor neither pays reward nor satisfies the ending combat");
        var final=Send(39,Death(StoryTrainContracts.EndingActor));
        check(Has(final,38)&&final.Count(f=>f.Class==0&&f.Op==31)==1&&
            player.SettlementStarted&&GameServer.StoryRoomCleared(player,StoryTrainContracts.Ending),
            "actual ending boss 415 sends exactly one terminal N31");
        check(EpicQuests.GetHuntCounts(player.Selected,StoryTrainContracts.Quest).SequenceEqual(new[]{1}) &&
            !CharStore.GetCompletedQuests(player.Selected).Contains(StoryTrainContracts.Quest),
            "original hunt ready once without forced quest hand-in");
        var duplicateDeath=Send(39,Death(StoryTrainContracts.EndingActor));
        check(!Has(duplicateDeath,31),"repeat ending actor removal does not publish another terminal result");
        var result=Send(46,new byte[16]);
        check(player.SettlementPublished&&Has(result,34)&&Has(result,35),
            "actual C46 opens normal result and reward screen after real terminal kill");
        var durable=new CharStore(cfg,log,folder).FindCharacter(row.Id)!;
        var durableState=JsonNode.Parse(durable.StateJson)!;
        check(durableState["story_clear_entry"]?.GetValue<long>()==player.DungeonEnteredAt.UtcTicks &&
            durable==player.Selected && !CharStore.GetCompletedQuests(durable).Contains(StoryTrainContracts.Quest),
            "one actual MySQL settlement receipt persists with original task hand-in still separate");
        var repeat=Send(46,new byte[16]);
        check(!Has(repeat,34)&&!Has(repeat,35)&&Saved()==durable&&
            new CharStore(cfg,log,folder).FindCharacter(row.Id)==durable,
            "actual repeated C46 cannot publish or persist a second clear");
        check(store.ValidateDb().Ok&&!File.Exists(Path.Combine(folder,"state","store.json")),
            "isolated MySQL state validates without local fallback");
    }
}
