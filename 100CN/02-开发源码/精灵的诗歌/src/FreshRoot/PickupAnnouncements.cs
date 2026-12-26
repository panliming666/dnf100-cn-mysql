#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record PickupAnnouncement(string Player,long Item,long Count,string Name,string Message,bool ItemLink);

public sealed partial class CharStore
{
    internal CharRow? ConfirmPickupAnnouncements(CharRow row)
    {
        var root=JsonNode.Parse(row.StateJson)!.AsObject();
        if(!root.Remove("pending_pickup_announcements"))return row;
        return CommitCharacterState(row,root.ToJsonString());
    }
}

public sealed partial class GameServer
{
    internal static (ushort Opcode,byte[] Body) PickupPacket(PickupAnnouncement notice,byte group,byte channel,CharRow row)
    {
        var codec=Encoding.GetEncoding(54936,EncoderFallback.ReplacementFallback,DecoderFallback.ExceptionFallback);
        string name=string.IsNullOrWhiteSpace(notice.Name)?$"物品{notice.Item}":notice.Name;
        string anchor="["+name+"]";
        string text=(string.IsNullOrWhiteSpace(notice.Message)?"{player} 获得了 {item} ×{count}":notice.Message)
            .Replace("{player}",notice.Player,StringComparison.Ordinal).Replace("{item}",anchor,StringComparison.Ordinal)
            .Replace("{count}",notice.Count.ToString(),StringComparison.Ordinal);
        byte[]? link=null;byte[]? message=null;
        var copies=CharStore.GetInventory(row).Where(i=>i.ItemId==notice.Item).ToArray();
        if(notice.ItemLink && copies.Length==1 && notice.Count==1 && EquipmentMetadata.WornSlot(notice.Item)>=0)
        {
            var gear=CharStore.GetCraftState(row).GetValueOrDefault(copies[0].Slot);
            // Do not invent enhanced/enchanted attributes absent from this link layout.
            if(gear==null || gear is {Forge:0,Value:0,EnchantCard:0} && string.IsNullOrEmpty(gear.Myth) &&
                string.IsNullOrEmpty(gear.Gems) && gear.Emblems is not {Length:>0})
            {
                int at=text.IndexOf(anchor,StringComparison.Ordinal);
                if(at>=0)
                {
                    var marked=codec.GetBytes("\u007f"+text[..at]+"\u007f"+anchor+"\u007f"+text[(at+anchor.Length)..]);
                    if(marked.Length<=256)
                    {
                        message=marked;link=new byte[207];link[0]=1;
                        uint color=EquipmentMetadata.Rarity(notice.Item) switch
                        {1=>0xFF66AAFFu,2=>0xFFCC99FFu,3=>0xFFFF99FFu,4=>0xFFFFCC00u,5=>0xFFFF6666u,6=>0xFFFF9900u,7=>0xFFFFD700u,_=>0xFFFFFFFFu};
                        BinaryPrimitives.WriteUInt32LittleEndian(link.AsSpan(1),color);
                        BinaryPrimitives.WriteUInt32LittleEndian(link.AsSpan(5),checked((uint)notice.Item));
                        BinaryPrimitives.WriteUInt32LittleEndian(link.AsSpan(9),gear?.Quality??0);
                        link[13]=checked((byte)(gear?.Upgrade??0));
                        BinaryPrimitives.WriteUInt16LittleEndian(link.AsSpan(15),checked((ushort)RepairCatalog.MaxDurability((int)notice.Item)));
                        BinaryPrimitives.WriteUInt32LittleEndian(link.AsSpan(198),uint.MaxValue);
                    }
                }
            }
        }
        if(message==null)
        {
            var chars=new StringBuilder();
            foreach(var rune in text.EnumerateRunes())
            { if(codec.GetByteCount(chars.ToString()+rune.ToString())>256)break;chars.Append(rune.ToString()); }
            message=codec.GetBytes(chars.ToString());
        }
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write((byte)11);writer.Write((ushort)group);writer.Write(channel);writer.Write((ushort)65534);
        var sender=codec.GetBytes("系统播报");writer.Write(sender.Length);writer.Write(sender);
        writer.Write(message.Length);writer.Write(message);if(link!=null)writer.Write(link);
        writer.Write(sender.Length);writer.Write(sender);
        return (link==null?(ushort)118:(ushort)358,stream.ToArray());
    }

    private async Task PublishPickupAnnouncementsAsync(Stream stream,GameSession s)
    {
        var row=s.Selected;
        if(row==null || !CurrentPlayer(s) || !row.StateJson.Contains("pending_pickup_announcements",StringComparison.Ordinal))return;
        var pending=JsonNode.Parse(row.StateJson)?["pending_pickup_announcements"] as JsonObject;
        if(pending==null)return;
        var notices=pending.Select(p=>p.Value?.Deserialize<PickupAnnouncement>()??throw new InvalidDataException("Invalid pickup notice")).ToArray();
        if(_store.ConfirmPickupAnnouncements(row) is not {} saved)return;
        ApplyTicketRow(s,saved);
        // Announcements are best-effort, at most once. Asset rewards were
        // already committed with the pickup and are not tied to network sends.
        var channel=ChannelOp1For(s);
        foreach(var notice in notices)
        {
            var packet=PickupPacket(notice,channel[7],channel[9],saved);
            foreach(var target in _online.Values.Where(t=>CurrentPlayer(t) && t.Phase is "Town" or "Dungeon"))
                await SendToSessionAsync(target,0,packet.Opcode,packet.Body,"pickup-announcement");
        }
        await SendAsync(stream,s,0,53,Packets.CeraWallet53(CharStore.GetCera(saved)),"pickup-reward-wallet53");
    }
}
