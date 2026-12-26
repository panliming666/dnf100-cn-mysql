using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    private void WriteGuildScene(byte[] template,GameSession s)
    {
        var view=_store.GuildFor(s.Selected,DateTimeOffset.UtcNow);
        // Mode0 tail follows the 14 native appearance rows, before variable
        // avatar, pet-name and character-name insertions move those fields.
        BinaryPrimitives.WriteUInt32LittleEndian(template.AsSpan(536),view==null?0u:(uint)view.Group.Id);
        BinaryPrimitives.WriteUInt32LittleEndian(template.AsSpan(540),view==null?0u:(uint)GuildExtensionRules.Group(view.Group,s.Selected!.Id));
    }
    private async Task PublishGuildExtensionAsync(Stream stream,GameSession s,GuildView v)
    {
        byte region=ChannelOp1For(s)[7];long now=DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        await SendAsync(stream,s,0,283,GuildExtensionPackets.Actor(v),"guild-identity283");
        await SendAsync(stream,s,0,1819,GuildExtensionPackets.Facilities(v.Group),"guild-facilities1819");
        await SendAsync(stream,s,0,1821,GuildExtensionPackets.Benefits(v.Group,v.Character,now),"guild-benefits1821");
        var trainer=v.Group.Extension.Trainer.GetValueOrDefault(v.Character,new byte[16]);
        if(GuildExtensionRules.Facility(v.Group,400001064).Contract<=now)trainer=trainer.Select(b=>b==3?(byte)2:b).ToArray();
        await SendAsync(stream,s,0,1822,trainer,"guild-trainer1822");
        var circles=v.Group.Extension.Circles;
        foreach(var old in s.LastGuildCircles.Values.Where(c=>!circles.ContainsKey(c.Id)))
            await SendAsync(stream,s,0,1908,GuildExtensionPackets.CircleChanged(old,v,region,2),"guild-group-removed1908");
        foreach(var c in circles.Values)
        {
            s.LastGuildCircles.TryGetValue(c.Id,out var old);
            uint action=old==null?1u:old.Leader!=c.Leader?3u:old.Name!=c.Name?4u:old.Description!=c.Description?5u:old.Password!=c.Password?6u:0;
            if(action!=0)await SendAsync(stream,s,0,1908,GuildExtensionPackets.CircleChanged(c,v,region,action),"guild-group-changed1908");
            foreach(int id in c.Members.Except(old?.Members??[]))await SendAsync(stream,s,0,1909,GuildExtensionPackets.CircleMemberChanged(c.Id,id,v,region,7),"guild-group-joined1909");
            foreach(int id in (old?.Members??[]).Except(c.Members))await SendAsync(stream,s,0,1909,GuildExtensionPackets.CircleMemberChanged(c.Id,id,v,region,8),"guild-group-left1909");
        }
        await SendAsync(stream,s,0,1912,GuildExtensionPackets.Circles(v,region),"guild-groups1912");
        await SendAsync(stream,s,0,1914,GuildExtensionPackets.CircleMembers(v,region),"guild-group-members1914");
        s.LastGuildCircles=new(circles);
    }
    private async Task RefreshGuildExtensionAsync(int guild)
    {
        foreach(var p in _online.Values.Where(CurrentPlayer).ToArray())
        {
            var v=_store.GuildFor(p.Selected,DateTimeOffset.UtcNow);
            if(v?.Group.Id!=guild||p.Stream==null||p.Phase!="Town")continue;
            try
            {
                await SendToSessionAsync(p,0,127,[GuildExtensionRules.Grade(v.Group,p.Selected.Id)],"guild-grade-refresh127");
                await SendToSessionAsync(p,0,2,UserInfo637For(p,2),"guild-identity-refresh2");
                await GuildShowAsync(p.Stream,p,v);await PublishGuildApplicationsAsync(p.Selected.Id);
            }
            catch(IOException){/* committed state is not replayed on a dead connection */}
        }
    }
    internal async Task<object> EditGuildManagementAsync(JsonElement payload)
    {
        if(!await _testCommandGate.WaitAsync(3000))throw new InvalidDataException("游戏正在处理其他操作，请稍后重试。");
        try
        {
            var result=_store.EditGuildManagement(payload,payload.GetProperty("requestId").GetString()??"");
            await RefreshGuildExtensionAsync(payload.GetProperty("guild").GetInt32());return result;
        }
        finally{_testCommandGate.Release();}
    }
    private async Task<bool> TryExtendedGuildAsync(Stream stream,GameSession s,ushort op,byte[] body)
    {
        if(op is not (126 or 740 or 741 or 1761 or 1762 or 1774 or 1775 or 1294 or 1296 or 1297 or 1298 or 1498 or 1499))return false;
        async Task Fail(){await SendAsync(stream,s,1,op,op is >=1294 and <=1298?[..Packets.Fail(34),0,0,0,0]:Packets.Fail(34),"guild-extension-rejected");}
        if(!CurrentPlayer(s)||s.Selected is not {} row||s.Phase!="Town"||_store.GuildFor(row,DateTimeOffset.UtcNow) is not {} view)
        {
            if(op==1499 && CurrentPlayer(s)&&s.Phase=="Town"&&body.Length==4&&body[0]<=1&&body[1]<=1)
                await SendAsync(stream,s,1,op,GuildExtensionPackets.RankingSearch(_store.GuildRankingRows(body[1]==1),body[0],body[1],Math.Max(1,(int)BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(2)))),"guild-rankings1499");
            else await Fail();return true;
        }
        byte region=ChannelOp1For(s)[7];
        string receipt=$"{row.Id}:{s.GuildRequestPrefix}:{s.GuildEpoch}:{s.GuildSequence}:{op}",input=Convert.ToHexString(body);
        GuildExtensionResult? result=null;
        try
        {
            switch(op)
            {
                case 740 when body.Length==5:
                    result=_store.GuildGrade(row,receipt,input,body[0],BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(1)),null);break;
                case 741:
                    int at=1;
                    if(body.Length<6||!NativeSocialText.Read(body,ref at,23,out var label)||at!=body.Length)break;
                    result=_store.GuildGrade(row,receipt,input,body[0],null,label);break;
                case 126:
                    int offset=1;
                    if(body.Length<7||body[0]!=region||!NativeSocialText.Read(body,ref offset,30,out var name)||offset!=body.Length-1)break;
                    int target=view.Members.FirstOrDefault(m=>m.Row.Name==name).Row?.Id??0;
                    if(target==0)break;
                    result=_store.GuildGrade(row,receipt,input,body[^1],null,null,target);break;
                case 1761 when body.AsSpan().IndexOfAnyExcept((byte)0)<0:
                    if(view.Group.Extension.Benefits.Any(b=>b.Craft&&b.Ends<=DateTimeOffset.UtcNow.ToUnixTimeSeconds()&&(b.Character==0||b.Character==row.Id)))
                    {
                        var completed=_store.CompleteGuildCrafts(row,receipt);
                        if(!completed.Ok){await Fail();return true;}
                        ApplyTicketRow(s,completed.Row);await DeliverOperatingMailAsync(s);
                        view=_store.GuildFor(s.Selected,DateTimeOffset.UtcNow)!;
                    }
                    await SendAsync(stream,s,1,op,Packets.Ack(),"guild-hall-ready1761");await PublishGuildExtensionAsync(stream,s,view);return true;
                case 1762 when body.Length>=25:
                    uint action=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13)),npc=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(17)),arg=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(21));
                    uint[]? slots=null;
                    if(action==6)
                    {
                        if(body.Length!=69)break;
                        slots=Enumerable.Range(0,12).Select(i=>BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(21+4*i))).ToArray();
                    }
                    else if(body.AsSpan(25).IndexOfAnyExcept((byte)0)>=0)break;
                    result=action is 1 or 2?_store.GuildFacilityAction(row,receipt,input,npc,action,arg):_store.GuildBenefitAction(row,receipt,input,action,npc,arg,slots);
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.Action(action,result.Ok?0u:14u),"guild-hall-action1762");break;
                case 1774 when body.Length==118:
                    uint id=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13)),groupAction=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(114));
                    if(groupAction==11){await SendAsync(stream,s,1,op,GuildExtensionPackets.Action(groupAction),"guild-group-list1774");await PublishGuildExtensionAsync(stream,s,view);return true;}
                    string Fixed(int start,int size)=>Encoding.GetEncoding(54936).GetString(body,start,size).Split('\0')[0];
                    uint actor=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(109));if(actor>ushort.MaxValue)break;
                    result=_store.GuildCircleAction(row,receipt,input,id,groupAction,Fixed(23,30),Fixed(53,51),Fixed(104,5),(int)actor,body[18]==1);
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.Action(groupAction,result.Ok?0u:1u),"guild-smallgroup1774");break;
                case 1775 when body.Length>=17 && body.AsSpan(17).IndexOfAnyExcept((byte)0)<0:
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.CircleInfo(view,BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13)),region),"guild-smallgroup-info1775");return true;
                case 1294 when body.AsSpan().IndexOfAnyExcept((byte)0)<0:
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.Envelopes(view,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),_store.GuildTakenToday(row.AccountId),_store.GuildEnvelopeSpent(row.AccountId)),"guild-envelope-list1294");return true;
                case 1296 when body.Length>=17 && body.AsSpan(17).IndexOfAnyExcept((byte)0)<0:
                    uint envelope=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13));
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.EnvelopeHistory(view.Group.Extension.Envelopes.FirstOrDefault(e=>e.Id==envelope)),"guild-envelope-history1296");return true;
                case 1297 when body.Length>=18 && body.AsSpan(18).IndexOfAnyExcept((byte)0)<0:
                    uint item=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13));
                    result=_store.GuildEnvelopeAction(row,receipt,input,true,item,body[17]);
                    if(result.Ok)await SendAsync(stream,s,1,op,GuildExtensionPackets.EnvelopeResult(item,(uint)result.Value),"guild-envelope-given1297");break;
                case 1298 when body.Length>=17 && body.AsSpan(17).IndexOfAnyExcept((byte)0)<0:
                    result=_store.GuildEnvelopeAction(row,receipt,input,false,BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(13)));
                    if(result.Ok)await SendAsync(stream,s,1,op,GuildExtensionPackets.EnvelopeResult(0,(uint)result.Value),"guild-envelope-taken1298");break;
                case 1498 when body.Length==2:
                    var ranks=_store.GuildRankingRows();uint rank=(uint)(Array.FindIndex(ranks,r=>r.G.Id==view.Group.Id)+1);
                    uint lastRank=(uint)(Array.FindIndex(_store.GuildRankingRows(true),r=>r.G.Id==view.Group.Id)+1);
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.Ranking(view,rank,DateTimeOffset.UtcNow,lastRank),"guild-rank1498");return true;
                case 1499 when body.Length==4 && body[0]<=1 && body[1]<=1:
                    await SendAsync(stream,s,1,op,GuildExtensionPackets.RankingSearch(_store.GuildRankingRows(body[1]==1),body[0],body[1],Math.Max(1,(int)BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(2)))),"guild-rankings1499");return true;
            }
            if(result is not {Ok:true}){if(result==null || op is not (1762 or 1774))await Fail();if(result!=null)await ActivityFeedbackAsync(stream,s,result.Message);return true;}
            ApplyTicketRow(s,_store.FindCharacter(row.Id)??result.Row);
            if(op is 126 or 740 or 741)await SendAsync(stream,s,1,op,op==126?[1,0,..body]:Packets.Ack(),"guild-grade-updated");
            await SendQuestInventoryChangesAsync(stream,s,row,s.Selected!);
            await RefreshGuildExtensionAsync(view.Group.Id);
        }
        catch(Exception ex) when(ex is ArgumentException or InvalidDataException or OverflowException or JsonException)
        {await Fail();}
        return true;
    }
}
