#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

namespace FreshRoot;

public sealed partial class CharStore
{
    // Native fixed crystal/soul warehouse, not the personal or account cargo.
    // Persist exactly one authority; CharRow contains a transient view so the
    // original item planners and their before/after packet projections agree.
    private sealed record FixedMaterialPool(int Version, long Revision, long[] Counts);
    private static readonly long[] AccountFixedIds =
    [
        3033,3034,3035,3036,3037,3262,
        10100115,10100116,10099773,10099774,10099775,10158124
    ];
    private static readonly string[] FixedSlotAttributes =
        ["equipment_lock","inventory_locks","sort_lock","unsealed","durability","equipment_craft","change_ability",AdventureExpiry];

    private static int FixedIndex(long item) => Array.IndexOf(AccountFixedIds,item);
    private static bool FixedSlot(long slot) => slot is >=363 and <=374;
    private static bool Number(JsonNode? node,out long value)
    {
        value=0;
        return node is JsonValue v && v.TryGetValue<long>(out value);
    }
    private static bool FixedEntry(JsonNode? node)
    {
        return node is JsonArray a &&
            (a.Count>0 && Number(a[0],out long slot) && FixedSlot(slot) ||
             a.Count>1 && Number(a[1],out long id) && FixedIndex(id)>=0);
    }
    private static bool ValidPool(FixedMaterialPool? pool) =>
        pool is {Version:1,Revision:>=0,Counts:{Length:12}} &&
        pool.Counts.All(x=>x is >=0 and <=int.MaxValue);
    private static long? ViewRevision(FixedMaterialPool pool) =>
        pool.Revision!=0 || pool.Counts.Any(x=>x!=0) ? pool.Revision : null;

    // Read the physical saved rows, not GetInventory: the latter intentionally
    // folds legacy souls to fixed cells and clamps their total. An ambiguous
    // source cannot prove ownership or a lossless account migration.
    private static bool ReadFixedRows(CharRow row,out long[] counts,out string reason)
    {
        counts=new long[AccountFixedIds.Length];reason="";
        var root=JsonNode.Parse(row.StateJson) as JsonObject;
        if(root==null){reason="invalid role state";return false;}
        if(root["inventory"] is JsonNode value)
        {
            if(value is not JsonArray inventory){reason="invalid inventory";return false;}
            foreach(var node in inventory)
            {
                if(!FixedEntry(node))continue;
                if(node is not JsonArray a || a.Count!=3 ||
                    !Number(a[0],out long slot)||!Number(a[1],out long item)||!Number(a[2],out long count))
                {reason="invalid fixed material row";return false;}
                int index=FixedIndex(item);
                if(index<0 || slot!=363+index || FixedCubeSlot(item)!=slot)
                {reason="legacy or misplaced fixed material";return false;}
                if(count<=0 || count>int.MaxValue || counts[index]!=0)
                {reason="duplicate or out-of-range fixed material";return false;}
                counts[index]=count;
            }
        }
        foreach(string name in FixedSlotAttributes)
        {
            if(root[name] is not JsonNode node)continue;
            if(node is not JsonObject map){reason="unreadable slot metadata: "+name;return false;}
            if(map.Any(pair=>long.TryParse(pair.Key,NumberStyles.None,CultureInfo.InvariantCulture,out long slot)&&FixedSlot(slot)))
            {reason="fixed slot metadata requires audit: "+name;return false;}
        }
        return true;
    }

    // Only use for rows that have already passed the exact canonical check.
    // Leave every other inventory row and all unrelated attributes untouched.
    private static CharRow ReplaceFixedRows(CharRow row,long[] before,long[] after,long? version)
    {
        if(before.SequenceEqual(after))
            return row.FixedMaterialRevision==version?row:row with {FixedMaterialRevision=version};
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if(root["inventory"] is not JsonArray inv)
        {
            inv=new JsonArray();root["inventory"]=inv;
        }
        for(int i=inv.Count-1;i>=0;i--)
            if(FixedEntry(inv[i]))inv.RemoveAt(i);
        for(int i=0;i<after.Length;i++)
            if(after[i]>0)inv.Add(new JsonArray(363+i,AccountFixedIds[i],after[i]));
        return row with {StateJson=root.ToJsonString(),FixedMaterialRevision=version};
    }

    private static void ProjectAccountFixedMaterials(FileDb db,string account,FixedMaterialPool pool)
    {
        for(int i=0;i<db.Characters.Count;i++)
        {
            var row=db.Characters[i];if(row.AccountId!=account)continue;
            if(!ReadFixedRows(row,out var before,out string reason))
                throw new InvalidDataException("共享固定材料投影失败: "+reason);
            var projected=ReplaceFixedRows(row,before,pool.Counts,ViewRevision(pool));
            if(projected!=row)db.Characters[i]=projected;
        }
    }

    // Import / startup uses the actual physical persisted role rows. Missing
    // per-account marker is a one-time legacy migration; existing authoritative
    // markers never add the role projections again.
    private bool PrepareAccountFixedMaterials(FileDb db,bool report=true)
    {
        bool changed=false;
        foreach(var account in db.Accounts)
        {
            string id=account.Id;
            if(db.AccountFixedMaterialBlocks?.ContainsKey(id)==true)continue;
            var roles=db.Characters.Where(c=>c.AccountId==id).ToArray();
            FixedMaterialPool? pool=null;
            bool known=db.AccountFixedMaterials?.TryGetValue(id,out pool)==true;
            string reason="";
            var sum=new long[AccountFixedIds.Length];
            if(known&&!ValidPool(pool))reason="invalid stored account fixed material version or amount";
            if(reason.Length==0)
            foreach(var row in roles)
            {
                if(!ReadFixedRows(row,out var values,out reason))break;
                if(known&&values.Any(n=>n!=0))
                {reason="account authority conflicts with persisted role fixed material rows";break;}
                for(int i=0;i<sum.Length;i++)
                {
                    sum[i]=checked(sum[i]+values[i]);
                    if(sum[i]>int.MaxValue){reason="legacy account fixed material sum exceeds native limit";break;}
                }
                if(reason.Length!=0)break;
            }
            if(reason.Length!=0)
            {
                db.AccountFixedMaterialBlocks??=new(StringComparer.Ordinal);
                db.AccountFixedMaterialBlocks[id]=reason;changed=true;
                if(report)_log.Write("account-fixed-materials migration blocked account="+id+" reason="+reason);
                continue;
            }
            if(!known)
            {
                db.AccountFixedMaterials??=new(StringComparer.Ordinal);
                pool=new FixedMaterialPool(1,0,sum);
                db.AccountFixedMaterials[id]=pool;changed=true;
            }
            ProjectAccountFixedMaterials(db,id,pool!);
        }
        return changed;
    }

    // A corrupted snapshot that already has an authority but also ambiguous
    // physical rows must not spend either copy. An old, never-migrated
    // blocked account keeps its original character behaviour and raw assets.
    private static JsonObject FixedRawPart(CharRow row)
    {
        var state=JsonNode.Parse(row.StateJson)!.AsObject();
        var picked=new JsonArray();
        if(state["inventory"] is JsonArray inv)
            foreach(var node in inv)if(FixedEntry(node))picked.Add(node?.DeepClone());
        var result=new JsonObject{["inventory"]=picked};
        foreach(string name in FixedSlotAttributes)
        {
            if(state[name] is JsonObject map)
            {
                var fields=new JsonObject();
                foreach(var pair in map)
                    if(long.TryParse(pair.Key,NumberStyles.None,CultureInfo.InvariantCulture,out long slot)&&FixedSlot(slot))
                        fields[pair.Key]=pair.Value?.DeepClone();
                if(fields.Count>0)result[name]=fields;
            }
            else if(state[name]!=null)result[name]=state[name]!.DeepClone();
        }
        return result;
    }

    // Called under the existing world gate before the durable world CAS.
    // Each existing role contributes only its own delta against the same
    // baseline account version. New and removed roles contribute nothing.
    private static void StageAccountFixedMaterials(FileDb candidate,FileDb baseline)
    {
        var oldPools=baseline.AccountFixedMaterials??new(StringComparer.Ordinal);
        var oldBlocks=baseline.AccountFixedMaterialBlocks??new(StringComparer.Ordinal);
        var candidatePools=candidate.AccountFixedMaterials??new(StringComparer.Ordinal);
        var sourceById=baseline.Characters.ToDictionary(c=>c.Id);
        var pools=new Dictionary<string,FixedMaterialPool>(StringComparer.Ordinal);
        var blocks=new Dictionary<string,string>(StringComparer.Ordinal);
        // Candidate may share the previous roster list. Never edit that list
        // while staging sibling projections.
        candidate.Characters=new(candidate.Characters);
        foreach(var account in candidate.Accounts)
        {
            string id=account.Id;
            var roles=candidate.Characters.Where(c=>c.AccountId==id).ToArray();
            if(oldBlocks.TryGetValue(id,out var blocked))
            {
                blocks[id]=blocked;
                if(oldPools.TryGetValue(id,out var conflicting))
                {
                    pools[id]=conflicting;
                    foreach(var row in roles)
                    {
                        if(sourceById.TryGetValue(row.Id,out var old)&&old.AccountId==id)
                        {
                            if(!JsonNode.DeepEquals(FixedRawPart(old),FixedRawPart(row)))
                                throw new InvalidOperationException("共享固定材料存档待核验，拒绝修改冲突余额。");
                        }
                        else if(FixedRawPart(row)["inventory"] is JsonArray {Count:>0})
                            throw new InvalidOperationException("共享固定材料存档待核验，拒绝写入新余额。");
                    }
                }
                continue;
            }
            bool existed=oldPools.TryGetValue(id,out var pool);
            pool??=new FixedMaterialPool(1,0,new long[AccountFixedIds.Length]);
            if(!ValidPool(pool)||existed&&(!candidatePools.TryGetValue(id,out var stagedPool)||
                !ValidPool(stagedPool)||stagedPool.Version!=pool.Version||stagedPool.Revision!=pool.Revision||
                !stagedPool.Counts.SequenceEqual(pool.Counts)))
                throw new InvalidOperationException("共享固定材料账号版本已变化，拒绝旧计划。");
            var delta=new long[AccountFixedIds.Length];
            bool touched=false;
            foreach(var row in roles)
            {
                if(!ReadFixedRows(row,out var values,out string reason))
                    throw new InvalidOperationException("共享固定材料位置或附加状态待核验: "+reason);
                if(sourceById.TryGetValue(row.Id,out var old)&&old.AccountId==id)
                {
                    if(row.FixedMaterialRevision!=ViewRevision(pool))
                        throw new InvalidOperationException("共享固定材料角色版本已变化，拒绝旧计划。");
                    for(int i=0;i<delta.Length;i++)
                    {
                        long change=values[i]-pool.Counts[i];
                        if(change!=0){touched=true;delta[i]=checked(delta[i]+change);}
                    }
                }
                else if(values.Any(n=>n!=0))
                    throw new InvalidOperationException("新建角色不能携带未授权固定材料余额。");
            }
            if(touched)
            {
                var counts=new long[delta.Length];
                for(int i=0;i<counts.Length;i++)
                {
                    counts[i]=checked(pool.Counts[i]+delta[i]);
                    if(counts[i]<0||counts[i]>int.MaxValue)
                        throw new InvalidOperationException("共享固定材料余额不足或超出原堆叠上限。");
                }
                pool=new FixedMaterialPool(1,checked(pool.Revision+1),counts);
            }
            pools[id]=pool;
            ProjectAccountFixedMaterials(candidate,id,pool);
        }
        candidate.AccountFixedMaterials=pools.Count==0?null:pools;
        candidate.AccountFixedMaterialBlocks=blocks.Count==0?null:blocks;
    }

    // Refresh only an already-authorized live role view. This is a read,
    // never a way to rebase a stale transaction candidate or ordinary state.
    internal (CharRow Row,List<(int Slot,long Item,long Count)> Changes)? RefreshFixedMaterialView(CharRow expected)
    {
        lock(_gate)
        {
            FixedMaterialPool? pool=null;
            if(_file.AccountFixedMaterialBlocks?.ContainsKey(expected.AccountId)==true ||
                _file.AccountFixedMaterials?.TryGetValue(expected.AccountId,out pool)!=true ||
                !ValidPool(pool) || expected.FixedMaterialRevision==ViewRevision(pool!))
                return null;
            var saved=_file.Characters.SingleOrDefault(r=>r.Id==expected.Id&&r.AccountId==expected.AccountId);
            if(saved==null || saved.FixedMaterialRevision!=ViewRevision(pool!) ||
                (saved with {StateJson="",FixedMaterialRevision=null})!=(expected with {StateJson="",FixedMaterialRevision=null}) ||
                !ReadFixedRows(expected,out var before,out _) ||
                !ReadFixedRows(saved,out var after,out _) || !after.SequenceEqual(pool!.Counts))
                return null;
            var empty=new long[AccountFixedIds.Length];
            var oldOrdinary=ReplaceFixedRows(expected,before,empty,null);
            var newOrdinary=ReplaceFixedRows(saved,after,empty,null);
            if(!JsonNode.DeepEquals(JsonNode.Parse(oldOrdinary.StateJson),JsonNode.Parse(newOrdinary.StateJson)))
                return null;
            var changes=new List<(int Slot,long Item,long Count)>();
            for(int i=0;i<before.Length;i++)
                if(before[i]!=after[i])
                    changes.Add((363+i,after[i]==0?uint.MaxValue:AccountFixedIds[i],after[i]));
            return (saved,changes);
        }
    }

    // Persist account authority and strip only its verified transient canonical
    // role rows. This copies the staged roster; the active in-memory rows are
    // never modified by durable serialization.
    private static FileDb FixedMaterialStorage(FileDb candidate)
    {
        if(candidate.AccountFixedMaterials==null)return candidate;
        var physical=candidate.StageRoster();
        var empty=new long[AccountFixedIds.Length];
        for(int i=0;i<physical.Characters.Count;i++)
        {
            var row=physical.Characters[i];
            if(candidate.AccountFixedMaterialBlocks?.ContainsKey(row.AccountId)==true||
                !candidate.AccountFixedMaterials.TryGetValue(row.AccountId,out var pool))continue;
            if(!ReadFixedRows(row,out var values,out string reason)||
                !values.SequenceEqual(pool.Counts)||row.FixedMaterialRevision!=ViewRevision(pool))
                throw new InvalidOperationException("共享固定材料角色投影与账号权威不一致: "+reason);
            physical.Characters[i]=ReplaceFixedRows(row,values,empty,null);
        }
        return physical;
    }
}
