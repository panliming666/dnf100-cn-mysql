#nullable enable
using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FreshRoot;

public static class FactionQuests
{
    internal const string QuestionAnswers="faction_question_answers";
    public static bool Handles(uint id)=>id is >=3870 and <=3874;
    internal static bool Question(uint id)=>id is 3868 or 3869;

    // The current embedded past-quests.json records these exact [answer]
    // dependencies. Do not invent defaults or alter the job split.
    internal static uint Branch(uint question,byte answer)=>(question,answer) switch
    {
        (3868,0)=>3870, (3868,1)=>3871, (3868,2)=>3873,
        (3869,0)=>3872, (3869,1)=>3874, _=>0
    };

    internal static bool TryAnswer(CharRow row,uint question,out byte? answer)
    {
        answer=null;
        if(!Question(question))return false;
        try
        {
            if(JsonNode.Parse(row.StateJson) is not JsonObject root)return false;
            if(root[QuestionAnswers] is null)return true;
            if(root[QuestionAnswers] is not JsonObject answers)return false;
            string key=question.ToString();
            if(!answers.ContainsKey(key))return true;
            if(answers[key] is not JsonValue value || !value.TryGetValue<byte>(out byte chosen) ||
               Branch(question,chosen)==0)return false;
            answer=chosen;
            return true;
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException)
        {return false;}
    }

    internal static bool CanAnswer(CharRow row,uint question)
    {
        if(!Question(question) || row.Level<85 || !QuestCatalog.CharacterEligible(row,question) ||
           !QuestCatalog.RequirementsMet(row,question))return false;
        var active=CharStore.GetAcceptedQuests(row);
        var done=CharStore.GetCompletedQuests(row);
        // A genuine earlier alliance (legacy or current) is never replaced.
        return active.Contains(question) && !done.Contains(question) &&
            !Handles(Choice(row)) && !active.Any(Handles) && !done.Any(Handles) &&
            !active.Any(q=>Question(q)&&q!=question) && !done.Any(q=>Question(q)&&q!=question);
    }

    internal static bool QuestionReady(CharRow row,uint question)
    {
        if(!CanAnswer(row,question) || !TryAnswer(row,question,out var answer) || answer==null)return false;
        try{return JsonNode.Parse(row.StateJson)?["wisdom_map_ready"]?[question.ToString()] is JsonValue v &&
                v.TryGetValue<bool>(out bool ready) && ready;}
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or FormatException)
        {return false;}
    }

    internal static byte CompletedFlag(CharRow row,uint id)
        =>Question(id) && TryAnswer(row,id,out var answer) && answer is {} selected
            ? checked((byte)(selected+1)) : (byte)1;

    public static uint Choice(CharRow row)=>row==null?0u:JsonNode.Parse(row.StateJson)?["faction_choice"]?.GetValue<uint>()??0u;
    public static bool Visible(CharRow row,uint id)
    {
        if(!Handles(id))return true;
        // Preserve earlier legitimate legacy selections. Never backfill a
        // missing answer from a branch or replace any saved alliance.
        var completed=CharStore.GetCompletedQuests(row);
        uint earlier=completed.FirstOrDefault(Handles);
        if(earlier!=0)return earlier==id;
        uint explicitChoice=Choice(row);
        if(Handles(explicitChoice))return explicitChoice==id;
        earlier=CharStore.GetAcceptedQuests(row).FirstOrDefault(Handles);
        if(earlier!=0)return earlier==id;
        foreach(uint question in new uint[]{3868,3869})
        {
            if(!completed.Contains(question))continue;
            if(!TryAnswer(row,question,out var answer))return false;
            if(answer is {} selected)return Branch(question,selected)==id;
        }
        return true;
    }

    internal static bool CanProgress(CharRow row,uint id) =>
        !Handles(id) || (row!=null && row.Level>=85 && Visible(row,id)
            && QuestCatalog.RequirementsMet(row,id) && !CharStore.GetCompletedQuests(row).Any(Handles));
}

public sealed partial class CharStore
{
    internal CharRow? ChooseFactionQuestion(CharRow row,uint question,byte answer)
    {
        if(FactionQuests.Branch(question,answer)==0 ||
           !FactionQuests.TryAnswer(row,question,out var previous))return null;
        if(GetCompletedQuests(row).Contains(question))
            return previous==answer && QuestCatalog.CharacterEligible(row,question) ? row : null;
        if(!FactionQuests.CanAnswer(row,question))return null;
        if(previous.HasValue)
            return previous==answer && FactionQuests.QuestionReady(row,question) ? row : null;
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if((root[FactionQuests.QuestionAnswers]??=new JsonObject()) is not JsonObject answers ||
           (root["wisdom_map_ready"]??=new JsonObject()) is not JsonObject ready)return null;
        string key=question.ToString();
        answers[key]=answer;
        ready[key]=true;
        // The answer and actual readiness belong to the same character CAS.
        return CommitCharacterState(row,root.ToJsonString());
    }
}
