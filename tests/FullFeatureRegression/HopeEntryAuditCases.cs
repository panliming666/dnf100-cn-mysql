using System.Text.Json.Nodes;
using FreshRoot;

internal static class HopeEntryAuditCases
{
    internal static void Run()
    {
        int assertions=0;
        void Check(bool condition,string name)
        {
            if(!condition)throw new InvalidOperationException("FAIL "+name);
            assertions++;
            Console.WriteLine("PASS "+name);
        }

        var now=new DateTimeOffset(2026,12,24,9,0,0,TimeSpan.FromHours(8));
        CharRow Role(int daily,int weekly,int fatigue)
        {
            var json=new JsonObject {
                ["completed_quests"]=new JsonArray(JsonValue.Create(6170)),
                ["hope_day"]=CharStore.DungeonCountsDay(now),
                ["hope_week"]=CharStore.DungeonCountsWeek(now),
                ["hope_daily"]=daily,["hope_weekly"]=weekly,
                ["fatigue_day"]=CharStore.FatigueDay(now),["fatigue"]=fatigue
            };
            return new(1,"hope_test",0,"希望",95,0,json.ToJsonString());
        }
        int Fatigue(CharRow row)=>JsonNode.Parse(row.StateJson)!["fatigue"]!.GetValue<int>();
        CharRow Enter(CharRow row,Guid token) => row with {
            StateJson=CharStore.PlanHopeEntry(row,token,0,now) ?? throw new InvalidOperationException("entry rejected")
        };
        CharRow Area(CharRow row,Guid token,int area) => row with {
            StateJson=CharStore.PlanHopeArea(row,token,0,area,now) ?? throw new InvalidOperationException("area rejected")
        };
        (byte Day,byte Week) Left(CharRow row)
        {
            byte[] body=CharStore.HopeEntryCounts(row,now);
            if(body.Length!=6 || BitConverter.ToUInt32(body,0)!=CharStore.HopeDungeon)
                throw new InvalidOperationException("Hope count packet changed format");
            return (body[4],body[5]);
        }

        var capped=Role(6,30,16);
        var initial=Role(5,29,16);
        var token=Guid.NewGuid();
        using(var normal=new GmPanelRates.Scope(new GmPanelRates.Rules()))
        {
            Check(CharStore.PlanHopeEntry(capped,token,0,now)==null,"ordinary admission rejects exhausted daily and weekly counts");
            Check(CharStore.PlanHopeEntry(Role(6,12,16),token,0,now)==null &&
                CharStore.PlanHopeEntry(Role(2,30,16),token,0,now)==null,"daily and weekly caps independently enforced");
            var after=Enter(initial,token);
            Check(CharStore.HopeSpent(after,now)==(6,30) && Left(after)==(0,0),
                "ordinary admission consumes one daily and weekly attempt");
            Check(Fatigue(after)==16 && CharStore.HopePaid(after,token,0),
                "ordinary admission keeps entry receipt without charging spawn room");
            Check(CharStore.PlanHopeEntry(after,token,0,now)==null,
                "ordinary replay cannot enter again");
        }

        CharRow latest;
        using(var freeEntries=new GmPanelRates.Scope(new GmPanelRates.Rules(enabled:true,unlimitedEntries:true)))
        {
            Check(Left(capped)==(6,30),"GM unlimited attempts project normal maximum remaining values");
            latest=Enter(capped,token);
            Check(CharStore.HopeSpent(latest,now)==(6,30) && CharStore.HopePaid(latest,token,0),
                "unlimited admission keeps the real counts and records a fresh receipt");
            Check(Fatigue(latest)==16,"unlimited admission still does not pre-charge fatigue");
            Check(CharStore.PlanHopeEntry(latest,token,0,now)==null,"unlimited duplicate ticket remains invalid");
            Check(CharStore.PlanHopeEntry(Role(6,30,3),Guid.NewGuid(),0,now)==null,
                "unlimited attempts do not waive fatigue eligibility");
            Check(CharStore.PlanHopeEntry(capped with {Level=94},Guid.NewGuid(),0,now)==null &&
                CharStore.PlanHopeEntry(capped with {StateJson="{}"},Guid.NewGuid(),0,now)==null,
                "unlimited attempts do not waive level or quest prerequisites");
            Check(CharStore.PlanHopeEntry(capped,Guid.Empty,0,now)==null &&
                CharStore.PlanHopeEntry(capped,Guid.NewGuid(),5,now)==null,
                "unlimited attempts still require a valid admission token and maze");
            var pending=JsonNode.Parse(capped.StateJson)!.AsObject();
            pending[CharStore.HopeQueue]=new JsonObject();
            Check(CharStore.PlanHopeEntry(capped with {StateJson=pending.ToJsonString()},Guid.NewGuid(),0,now)==null,
                "unlimited admission may not overwrite a pending card receipt");
            Check(CharStore.PlanHopeArea(latest,token,0,1,now)==null,"cannot charge a later area before the first");
            latest=Area(latest,token,0);
            Check(Fatigue(latest)==12,"first paid area costs four fatigue under unlimited entries");
            Check(CharStore.PlanHopeArea(latest,token,0,0,now)==latest.StateJson,"replayed paid area does not debit fatigue");
            latest=Area(Area(Area(latest,token,1),token,3),token,6);
            int mask=(1<<0)|(1<<1)|(1<<3)|(1<<6);
            Check(Fatigue(latest)==0 && CharStore.HopeAreasPaid(latest,mask),
                "four distinct paid areas debit sixteen fatigue and record the full payment mask");
            Check(CharStore.HopeSpent(latest,now)==(6,30),"area charges never consume attempts under unlimited mode");
            var next=Enter(initial,Guid.NewGuid());
            Check(CharStore.HopeSpent(next,now)==(5,29),"unlimited admission does not consume available attempts either");
        }

        using(var normal=new GmPanelRates.Scope(new GmPanelRates.Rules()))
        {
            Check(CharStore.HopeSpent(latest,now)==(6,30) && Left(latest)==(0,0),
                "disabling GM unlimited mode restores original remaining counts");
            Check(CharStore.PlanHopeEntry(latest,Guid.NewGuid(),0,now)==null,
                "ordinary cap cannot be bypassed by a previous unlimited admission");
        }
        using(var multiplier=new GmPanelRates.Scope(new GmPanelRates.Rules(enabled:true,fatigue:2,unlimitedEntries:true)))
        {
            Check(CharStore.PlanHopeEntry(Role(6,30,7),Guid.NewGuid(),0,now)==null,
                "unlimited entries honors doubled fatigue eligibility");
            var doubledToken=Guid.NewGuid();
            var doubled=Enter(capped,doubledToken);
            Check(Fatigue(Area(doubled,doubledToken,0))==8,
                "unlimited entries honors the configured area fatigue multiplier");
        }
        Console.WriteLine($"Operation Hope entry contract: {assertions} assertions passed.");
    }
}
