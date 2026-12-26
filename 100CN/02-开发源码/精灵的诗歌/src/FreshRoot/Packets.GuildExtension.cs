using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace FreshRoot;

internal static class GuildExtensionPackets
{
    private static byte[] Build(Action<BinaryWriter> write){using var m=new MemoryStream();using var w=new BinaryWriter(m);write(w);return m.ToArray();}
    internal static void Fixed(BinaryWriter w,string text,int size){var bytes=new byte[size];var raw=Encoding.GetEncoding(54936).GetBytes(text);raw.AsSpan(0,Math.Min(raw.Length,size-1)).CopyTo(bytes);w.Write(bytes);}
    private static void Text(BinaryWriter w,string text){var b=Encoding.GetEncoding(54936).GetBytes(text);w.Write(b.Length);w.Write(b);}
    internal static byte[] Actor(GuildView v)=>Build(w=>{w.Write((ushort)v.Character);w.Write((uint)v.Group.Id);Text(w,v.Group.Name);});
    internal static byte[] Facilities(GuildGroup g)=>Build(w=>{foreach(uint npc in GuildExtensionRules.Npcs){var f=GuildExtensionRules.Facility(g,npc);w.Write(npc);w.Write((uint)f.Level);w.Write((uint)f.Upgrade);w.Write((uint)f.Contract);}});
    internal static byte[] Action(uint action,uint error=0)=>Build(w=>{w.Write((byte)1);w.Write(action);w.Write(error);});
    internal static byte[] Benefits(GuildGroup g,int actor,long now)=>Build(w=>
    {
        foreach(int owner in new[]{0,actor})
        {
            int slots=owner==0?40:50;var rows=g.Extension.Benefits.Where(b=>b.Character==owner&&b.Ends>now)
                .Where(b=>b.Craft||!GuildBenefits.All.TryGetValue(b.Id,out var spec)||spec.Npc<400001064||GuildExtensionRules.Facility(g,spec.Npc).Contract>now).Take(slots).ToArray();
            foreach(var b in rows){w.Write(b.Id);w.Write((short)b.Value);w.Write((ushort)0);w.Write((uint)b.Ends);}
            w.Write(new byte[(slots-rows.Length)*12]);
        }
    });
    private static void Circle(BinaryWriter w,GuildCircle c,GuildView v,byte region)
    {
        w.Write(c.Id);w.Write(0u);w.Write((byte)0);w.Write((byte)0);w.Write((byte)Math.Min(255,GuildCN.MemberLimit));w.Write((byte)(c.Password.Length>0?1:0));
        Fixed(w,c.Name,30);Fixed(w,c.Description,51);Fixed(w,v.Members.FirstOrDefault(m=>m.Row.Id==c.Leader).Row?.Name??"",31);
        w.Write((uint)c.Leader);w.Write(region);w.Write(new byte[3]);
    }
    internal static byte[] Circles(GuildView v,byte region)=>Build(w=>
    {
        var rows=v.Group.Extension.Circles.Values.OrderBy(c=>c.Id).Take(10).ToArray();foreach(var c in rows)Circle(w,c,v,region);w.Write(new byte[(10-rows.Length)*132]);
    });
    internal static byte[] CircleChanged(GuildCircle circle,GuildView view,byte region,uint action)=>Build(w=>{w.Write(action);Circle(w,circle,view,region);});
    internal static byte[] CircleMemberChanged(uint id,int actor,GuildView view,byte region,uint action)=>Build(w=>
    {
        w.Write(id);w.Write((ushort)0);w.Write((uint)actor);w.Write(region);w.Write(action);Fixed(w,view.Members.FirstOrDefault(m=>m.Row.Id==actor).Row?.Name??"",30);
    });
    internal static byte[] CircleMembers(GuildView v,byte region)=>Build(w=>
    {
        var rows=v.Group.Extension.Circles.Values.SelectMany(c=>c.Members.Where(id=>v.Members.Any(m=>m.Row.Id==id)).Select(id=>(c.Id,Actor:id))).Take(1000).ToArray();
        w.Write((uint)rows.Length);foreach(var row in rows){w.Write(row.Id);w.Write((uint)row.Actor);w.Write(region);w.Write(new byte[3]);}w.Write(new byte[(1000-rows.Length)*12]);
    });
    internal static byte[] CircleInfo(GuildView v,uint id,byte region)=>Build(w=>
    {
        w.Write((byte)1);var c=v.Group.Extension.Circles.GetValueOrDefault(id);
        if(c==null){w.Write(1u);w.Write(new byte[91]);return;}
        w.Write(0u);w.Write(c.Id);w.Write((byte)(c.Password.Length>0?1:0));Fixed(w,c.Name,30);Fixed(w,c.Description,51);w.Write((uint)c.Leader);w.Write(region);
    });
    internal static byte[] Envelopes(GuildView v,long now,int taken,int spent=0)=>Build(w=>
    {
        var rows=v.Group.Extension.Envelopes.Where(e=>e.Ends+86400>now).Take(500).ToArray();
        w.Write((byte)1);w.Write((ushort)v.Members.Length);w.Write((uint)spent);w.Write((uint)taken);w.Write((uint)rows.Length);
        foreach(var e in rows){w.Write(e.Id);w.Write(e.Item);Fixed(w,e.Sender,30);w.Write((byte)(e.Shares-e.Takes.Length));w.Write((byte)(e.Ends<=now||e.Takes.Length==e.Shares?1:0));w.Write((uint)e.Ends);}
    });
    internal static byte[] EnvelopeHistory(GuildEnvelope? envelope)=>Build(w=>
    {
        w.Write((byte)1);var rows=envelope?.Takes??[];w.Write((uint)rows.Length);
        for(int i=0;i<rows.Length;i++){w.Write((byte)(i+1));Fixed(w,rows[i].Name,30);w.Write((uint)rows[i].Amount);w.Write((byte)0);}
    });
    internal static byte[] EnvelopeResult(uint item,uint value)=>Build(w=>{w.Write((byte)1);w.Write(0u);w.Write(item);w.Write(value);});
    internal static byte[] Ranking(GuildView view,uint rank,DateTimeOffset now,uint lastRank=0)=>Build(w=>
    {
        var current=view.Group.Extension.MonthScores;var last=view.Group.Extension.LastRank;
        w.Write((byte)1);w.Write((uint)view.Group.Id);w.Write(rank);w.Write((float)current.Sum(v=>(double)v));w.Write(lastRank);w.Write((float)last.Sum(v=>(double)v));w.Write(view.Group.Extension.PreviousRank);w.Write(0f);
        foreach(var rows in new[]{current,last}){w.Write((float)rows[0]);w.Write((float)rows[1]);w.Write((float)rows[3]);w.Write(new byte[12]);}
        foreach(var rows in new[]{current,last}){w.Write((float)rows[4]);w.Write((float)rows[5]);w.Write(new byte[8]);w.Write((float)rows[2]);}
    });
    internal static byte[] RankingSearch((GuildGroup G,string Leader,int Members,uint Score)[] all,byte query,byte category,int page)=>Build(w=>
    {
        var rows=all.Skip((page-1)*20).Take(20).ToArray();w.Write((byte)1);w.Write(query);w.Write((ushort)((all.Length+19)/20));w.Write((ushort)rows.Length);
        for(int i=0;i<rows.Length;i++){var r=rows[i];w.Write((uint)r.G.Id);w.Write((uint)((page-1)*20+i+1));w.Write((float)r.Score);w.Write(1u);w.Write(0u);Fixed(w,r.G.Name,23);Fixed(w,r.Leader,30);w.Write((byte)0);w.Write((ushort)r.Members);w.Write((byte)r.G.Tier);w.Write(new byte[3]);}
    });
}
