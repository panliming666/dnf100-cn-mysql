#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FreshRoot;

public static partial class QuestCatalog
{
    // Only the intersection of the two existing CN100 native catalog views.
    // No task completion, reward, growth, scene or inventory state is applied.
    internal static bool GmMainlineMetadataMatches(PastQuests.Definition d,CharRow row)
    {
        if(!ById.Value.TryGetValue(d.Id,out var q)||q.Min!=d.Level||row.Level>q.Max||
           q.Grade!=(d.Parent==0?"`[epic]`":"`[sub]`")||
           q.Job.Replace("`","").Replace("[","").Replace("]","")!=d.Job||
           q.Grow!=d.Grow||q.Stage!=d.Awakening||
           q.Event!=0||q.EventOnly||q.BookItem!=0||Shared(d.Id)||q.Awakening!=0||
           q.EquipSlotBit!=0||q.AnswerParent!=0||q.Chain is 3 or 4 or 10 or 20||
           d.Id is 999 or 6423||PetProgress.Evolves(d.Id))return false;
        static string[] Groups(IEnumerable<uint[]> groups)=>groups.Where(g=>g.Length>0)
            .Select(g=>string.Join(",",g.Order())).Order(StringComparer.Ordinal).ToArray();
        static string[] Targets(int[][]? targets)=>(targets??[]).Select(t=>string.Join(",",t))
            .Order(StringComparer.Ordinal).ToArray();
        if(!Groups(d.Required).SequenceEqual(Groups(new[]{q.Previous}.Concat(q.OtherPrevious??[])))||
           !d.Collisions.Order().SequenceEqual(q.Excluded.Order())||
           !Targets(d.Targets).SequenceEqual(Targets(q.Targets))||
           !Targets(d.NonTargets).SequenceEqual(Targets(q.NonTargets)))return false;
        if(d.Parent!=0&&EpicQuests.ParentOf(d.Id)!=d.Parent)return false;
        if(!EpicQuests.RequiredSubs(d.Id).Order().SequenceEqual(d.Children.Order())||
           d.Children.Length>0&&!EpicQuests.NeedsAllSteps(d.Id))return false;
        return CharacterEligible(row,d.Id)&&BladeSongRestrictions.CanAcceptQuest(row,d.Id);
    }
    internal static bool GmMainlinePrerequisites(uint id,HashSet<uint> completed)
        =>ById.Value.TryGetValue(id,out var q)&&RequirementsMet(q,completed);
}

public static partial class PastQuests
{
    internal sealed record GmMainlineView(bool Eligible,string Reason,int Count,uint[] Ids);

    // Current native storage has explicit initialized fields rather than the
    // Gitee profile wrapper. Never infer tutorial completion from level alone
    // or parse missing/malformed character fields as their defaults.
    private static bool TryGmMainlineState(CharRow row,out HashSet<uint> done,out HashSet<uint> active)
    {
        done=[];active=[];
        if(row.Id<=0||string.IsNullOrWhiteSpace(row.AccountId)||row.Level is <2 or >100||row.Job is <0 or >15)return false;
        try
        {
            using var json=JsonDocument.Parse(row.StateJson);
            var root=json.RootElement;
            if(root.ValueKind!=JsonValueKind.Object||
               !root.TryGetProperty("level",out var level)||!level.TryGetInt32(out int lv)||lv!=row.Level||
               !root.TryGetProperty("job",out var job)||!job.TryGetInt32(out int nativeJob)||nativeJob!=row.Job||
               !root.TryGetProperty("grow_type",out var grow)||!grow.TryGetInt32(out int nativeGrow)||nativeGrow is <0 or >255||
               nativeGrow!=CharStore.GetGrowType(row)||
               !root.TryGetProperty("tutorial_finished",out var tutorial)||tutorial.ValueKind!=JsonValueKind.True)return false;
            static bool ReadIds(JsonElement root,string key,HashSet<uint> list)
            {
                if(!root.TryGetProperty(key,out var array)||array.ValueKind!=JsonValueKind.Array)return false;
                foreach(var element in array.EnumerateArray())
                    if(!element.TryGetUInt32(out uint id)||id==0||!list.Add(id))return false;
                return true;
            }
            return ReadIds(root,"completed_quests",done)&&ReadIds(root,"accepted_quests",active)&&!done.Overlaps(active);
        }
        catch(Exception ex)when(ex is JsonException or InvalidOperationException){return false;}
    }

    // Independent GM *read-only* preview. Unlike ordinary past quests the
    // original Gitee GM rule considers the current level inclusively. A
    // candidate is not an executable completion plan or reward entitlement.
    internal static GmMainlineView GmMainlinePreview(CharRow row)
    {
        if(!TryGmMainlineState(row,out var done,out var active))
            return new(false,"角色须已初始化、完成引导且达到2级。",0,[]);
        var definitions=Data.Value;
        if(definitions==null||definitions.Length==0||
           definitions.Any(q=>q==null||q.Id==0||q.Children==null||q.Required==null||q.Collisions==null||
               q.Targets==null||q.NonTargets==null||q.Answers==null)||
           definitions.Select(q=>q.Id).Distinct().Count()!=definitions.Length)
            return new(false,"主线目录不可核验。",0,[]);
        var all=definitions.ToDictionary(q=>q.Id);
        var questions=definitions.SelectMany(q=>q.Answers).Where(a=>a.Length==2&&a[0]>0).Select(a=>(uint)a[0]).ToHashSet();
        // No default answer is invented. The current CN100 stores native
        // answers separately; even a previously saved answer remains on the
        // normal original question path rather than this narrow preview.
        var qualified=definitions.Where(q=>q.Level<=row.Level&&!questions.Contains(q.Id)&&q.Answers.Length==0&&
            !FactionQuests.Handles(q.Id)&&!LevelStory.ExcludedFromSkip(q.Id)&&CharacterMatches(q,row)&&
            QuestCatalog.GmMainlineMetadataMatches(q,row)).Select(q=>q.Id).ToHashSet();
        var roots=definitions.Where(q=>q.Parent==0&&q.Epic&&qualified.Contains(q.Id)).OrderBy(q=>q.Id).ToArray();
        var flags=done.ToHashSet();
        bool Required(Definition q,HashSet<uint> pending)=>(q.Required.Length==0||
            q.Required.Any(g=>g.Length>0&&g.All(id=>flags.Contains(id)||pending.Contains(id))))&&
            QuestCatalog.GmMainlinePrerequisites(q.Id,flags.Concat(pending).ToHashSet());
        bool Conflict(Definition q,uint id)=>q.Collisions.Contains(id)||
            all.TryGetValue(id,out var other)&&other.Collisions.Contains(q.Id)||
            id!=q.Id&&QuestCatalog.NorthmyreChoice(q.Id)&&QuestCatalog.NorthmyreChoice(id);
        bool Conflicts(Definition q,HashSet<uint> pending)=>flags.Any(id=>Conflict(q,id))||
            active.Any(id=>id!=q.Id&&Conflict(q,id))||pending.Any(id=>Conflict(q,id));
        bool Tree(Definition q,HashSet<uint> pending,HashSet<uint> visiting)
        {
            if(flags.Contains(q.Id)||pending.Contains(q.Id))return true;
            if(!qualified.Contains(q.Id)||!visiting.Add(q.Id)||!Required(q,pending)||Conflicts(q,pending))return false;
            // Do not resolve an unsaved ambiguous alternative by catalog order.
            if(q.Parent==0&&!active.Contains(q.Id)&&roots.Any(other=>other.Id!=q.Id&&!flags.Contains(other.Id)&&
               Conflict(q,other.Id)&&Required(other,pending)&&!Conflicts(other,pending)))return false;
            foreach(uint id in q.Children)
            {
                if(!all.TryGetValue(id,out var child)||child.Parent!=q.Id||!Tree(child,pending,visiting))return false;
            }
            visiting.Remove(q.Id);pending.Add(q.Id);return true;
        }
        bool changed;
        do
        {
            changed=false;
            foreach(var q in roots)
            {
                if(flags.Contains(q.Id))continue;
                var pending=new HashSet<uint>();
                if(!Tree(q,pending,new()))continue;
                changed|=pending.Count>0;flags.UnionWith(pending);
            }
        }while(changed);
        uint[] ids=flags.Except(done).Order().ToArray();
        return new(true,"只读候选；未知分支、问答和专用资格保留原流程，不生成写入令牌。",ids.Length,ids);
    }
}
