#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record RenameEntitlement(uint Source,long Granted,long NextAllowed,Dictionary<string,long> Reserved);
internal sealed record CharacterRenameRequest(byte Index,string OldName,string NewName,byte Reason)
{
    internal static Encoding Codec
    { get {Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);return Encoding.GetEncoding(54936,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);} }
    internal static bool ValidName(string name)
    {
        try{return name.Length>0 && name==name.Trim() && !name.Any(c=>char.IsControl(c)||char.IsWhiteSpace(c)||"\\/:*?\"<>|".Contains(c)) && Codec.GetByteCount(name)<=12;}
        catch(EncoderFallbackException){return false;}
    }
    internal static CharacterRenameRequest? Read(byte[] body)
    {
        try
        {
            int at=1;
            string ReadName(int limit)
            {
                if(at+4>body.Length)throw new InvalidDataException();
                uint count=BinaryPrimitives.ReadUInt32LittleEndian(body.AsSpan(at));at+=4;
                if(count==0||count>limit||count>body.Length-at)throw new InvalidDataException();
                string text=Codec.GetString(body,at,(int)count);at+=(int)count;
                if(text.Contains('\0'))throw new InvalidDataException();return text;
            }
            if(body.Length<12)return null;
            var old=ReadName(30);var name=ReadName(12);
            if(at>=body.Length || body[at] is not (1 or 2) || body.Length-at-1>15 ||
                body.AsSpan(at+1).IndexOfAnyExcept((byte)0)>=0 || !ValidName(name))return null;
            return new(body[0],old,name,body[at]);
        }
        catch(Exception e) when(e is InvalidDataException or DecoderFallbackException or ArgumentException){return null;}
    }
    internal static RenameEntitlement State(CharRow row) => JsonNode.Parse(row.StateJson)?["character_rename"]?.Deserialize<RenameEntitlement>()
        ?? new(0,0,0,new());
    internal static bool Imported(string name)=>Regex.IsMatch(name,"^[0-9]+_.+",RegexOptions.CultureInvariant);
}

public sealed partial class CharStore
{
    internal CharRow? ActivateCharacterRename(CharRow row,ushort? slot,int price,long now)
    {
        var state=CharacterRenameRequest.State(row);
        if(row.Level<1 || now<=0 || state.Source!=0 || state.NextAllowed>now || price<0 || (slot.HasValue && price!=0))return null;
        string changed=row.StateJson;
        if(slot is {} bagSlot)
        {
            var inventory=GetInventory(row);
            if(LockedInBag(row,bagSlot) || !ConsumeCraft(inventory,bagSlot,2660698,1))return null;
            changed=WithInventory(changed,inventory);
        }
        else
        {
            if(price<=0 || GetCera(row)<price)return null;
            changed=WithCera(changed,GetCera(row)-price);
        }
        var root=JsonNode.Parse(changed)!.AsObject();
        root["character_rename"]=JsonSerializer.SerializeToNode(state with {Source=slot.HasValue?2660698u:2682290u,Granted=now});
        return CommitCharacterState(row,root.ToJsonString());
    }

    private bool RenameNameReserved(string name,long now) => _file.Characters.Any(c=>
        CharacterRenameRequest.State(c).Reserved.Any(p=>p.Value>now && string.Equals(p.Key,name,StringComparison.OrdinalIgnoreCase)));

    internal bool RenameCharacter(string account,IReadOnlyList<CharRow> expected,CharacterRenameRequest request,long now,out List<CharRow> roster)
    {
        lock(_gate)
        {
            roster=_file.Characters.Where(c=>c.AccountId==account).OrderBy(c=>c.Slot).ToList();
            if(!roster.SequenceEqual(expected) || request.Index>=roster.Count || !CharacterRenameRequest.ValidName(request.NewName))return false;
            var row=roster[request.Index];var state=CharacterRenameRequest.State(row);
            bool forced=state.Source==0 && CharacterRenameRequest.Imported(row.Name);
            if(row.Name!=request.OldName || !forced && (state.Source is not (2660698 or 2682290) || now<state.Granted || now<state.NextAllowed) ||
                string.Equals(row.Name,request.NewName,StringComparison.OrdinalIgnoreCase) ||
                _file.Characters.Any(c=>string.Equals(c.Name,request.NewName,StringComparison.OrdinalIgnoreCase)) || RenameNameReserved(request.NewName,now))return false;
            var reserved=state.Reserved.Where(p=>p.Value>now).ToDictionary(p=>p.Key,p=>p.Value);
            reserved[row.Name]=checked(now+180L*86400);
            var root=JsonNode.Parse(row.StateJson)!.AsObject();
            root["character_rename"]=JsonSerializer.SerializeToNode(new RenameEntitlement(0,0,checked(now+90L*86400),reserved));
            var updated=row with {Name=request.NewName,StateJson=root.ToJsonString()};
            var next=_file.StageRoster();next.Characters[next.Characters.FindIndex(c=>c.Id==row.Id)]=updated;
            try{SaveFile(next);}
            catch(Exception ex) when(ex is IOException or System.Data.Common.DbException or InvalidOperationException){return false;}
            roster[request.Index]=updated;return true;
        }
    }
}

public sealed partial class GameServer
{
    private async Task ActivateRenameAsync(Stream stream,GameSession s,byte[] body)
    {
        var before=s.Selected;
        var saved=CurrentPlayer(s) && s.Phase=="Town" && before!=null && body.Length is >=2 and <=16 &&
            body.AsSpan(2).IndexOfAnyExcept((byte)0)<0
            ? _store.ActivateCharacterRename(before,BinaryPrimitives.ReadUInt16LittleEndian(body),0,DateTimeOffset.UtcNow.ToUnixTimeSeconds()):null;
        if(saved!=null){ApplyTicketRow(s,saved);await SendQuestInventoryChangesAsync(stream,s,before!,saved);}
        await SendAsync(stream,s,1,501,saved==null?Packets.Fail(20):Packets.Ack(),"rename-activate501");
    }

    private async Task RenameCharacterAsync(Stream stream,GameSession s,byte[] body)
    {
        bool success=false;
        if(s.Authed && s.Account!=null && s.Selected==null && s.Phase=="CharacterList" && CharacterRenameRequest.Read(body) is {} request)
        {
            if(s.RenameReplay is {} replay && replay.Request==request && replay.Account==s.Account &&
                request.Index<s.Roster.Count && s.Roster[request.Index].Name==request.NewName)success=true;
            else if(_store.RenameCharacter(s.Account,s.Roster,request,DateTimeOffset.UtcNow.ToUnixTimeSeconds(),out var roster))
            { s.Roster=roster;s.RenameReplay=(s.Account,request);success=true; }
        }
        await SendAsync(stream,s,1,135,success?Packets.Ack():Packets.Fail(19),"character-rename135");
    }

    private async Task<bool> BuyRenameAsync(Stream stream,GameSession s,uint product,int quantity,CashShopCatalog.Offer offer)
    {
        if(product!=100902)return false;
        var before=s.Selected;
        var saved=CurrentPlayer(s) && s.Phase=="Town" && before!=null && quantity==1 && offer.Item==2682290 && offer.Cera>0
            ? _store.ActivateCharacterRename(before,null,checked((int)offer.Cera),DateTimeOffset.UtcNow.ToUnixTimeSeconds()):null;
        if(saved!=null)ApplyTicketRow(s,saved);
        await SendAsync(stream,s,1,64,saved==null?Packets.CashShopRejected(20,product):Packets.CashShopPurchased(product,0,0),"rename-buy64");
        if(saved!=null)await SendAsync(stream,s,0,53,Packets.CeraWallet53(CharStore.GetCera(saved)),"rename-wallet53");
        return true;
    }
}
