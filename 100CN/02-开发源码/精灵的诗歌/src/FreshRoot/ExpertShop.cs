using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record ExpertShop(byte Kind,byte Grade,uint Fee,ushort X,ushort Y)
{
    internal uint Town {get;init;}
    internal uint Area {get;init;}
    // S100 N525 at 1430860B0: unlike the older N538, both town and area
    // are U32. N526 at 142D4F200 removes the object by its U16 owner.
    internal byte[] Notice(ushort actor)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream);
        writer.Write(Kind);writer.Write(actor);writer.Write(1u);writer.Write(Grade);
        writer.Write(Town);writer.Write(Area);writer.Write(X);writer.Write(Y);writer.Write(Fee);writer.Write((byte)0);
        if(Kind==3)writer.Write((byte)0);
        return stream.ToArray();
    }
    internal byte[] Enter(uint durability) => [1,0,Grade,..BitConverter.GetBytes(Fee),..BitConverter.GetBytes(durability)];
    // S100 native 142D516AE: U8 kind, length-prefixed grade string,
    // U32 fee, U16 x/y and U16 extractor slot (FFFF for own machine).
    internal static ExpertShop? Read(ReadOnlySpan<byte> body)
    {
        if (body.Length<15 || body[0] is not (0 or 3)) return null;
        uint size=BinaryPrimitives.ReadUInt32LittleEndian(body[1..]);
        if (size!=1 || body.Length!=16 || body[5] is <1 or >11 ||
            BinaryPrimitives.ReadUInt16LittleEndian(body[14..])!=ushort.MaxValue) return null;
        uint fee=BinaryPrimitives.ReadUInt32LittleEndian(body[6..]);
        return fee<=1000000 ? new(body[0],body[5],fee,
            BinaryPrimitives.ReadUInt16LittleEndian(body[10..]),BinaryPrimitives.ReadUInt16LittleEndian(body[12..])) : null;
    }
}

public sealed partial class GameServer
{
    private async Task OpenExpertShopAsync(Stream stream,GameSession s,byte[] body)
    {
        var shop=ExpertShop.Read(body);
        var state=ExpertJobs.State(s.Selected);
        bool valid=CurrentPlayer(s) && s.Phase=="Town" && s.SpecialRunKind==0 &&
            s.PendingStoryWalk==null && shop!=null && s.Selected!=null &&
            ExpertJobs.Current(s.Selected)==(shop.Kind==0 ? 3 : 1) &&
            (state?["machine_level"]?.GetValue<int>()??0)==shop.Grade &&
            (state?["durability"]?.GetValue<int>()??0)>0 &&
            Math.Abs(s.X-shop.X)<=512 && Math.Abs(s.Y-shop.Y)<=256;
        if (!valid)
        {
            // ACK590's native common failure decoder releases the modal wait.
            await SendAsync(stream,s,1,590,Packets.Fail(20),"expert-shop-rejected590");
            return;
        }
        s.ExpertShop=shop=shop! with {Town=s.Town,Area=s.Area};
        await SendAsync(stream,s,0,205,ExpertJobs.Details(s.Selected),"expert-shop-details205");
        await SendAsync(stream,s,0,525,shop.Notice((ushort)s.Selected.Id),"expert-shop-created525");
        foreach(var viewer in _online.Values.Distinct().Where(v=>SharesTown(s,v)))
            await SendToSessionAsync(viewer,0,525,shop.Notice((ushort)s.Selected.Id),"expert-shop-peer-created525");
        await SendAsync(stream,s,1,590,Packets.Ack(),"expert-shop-open590");
    }

    private async Task CloseExpertShopAsync(Stream stream,GameSession s,byte[] body)
    {
        // 142D517C0 emits empty C592 without entering a pending-ACK state.
        if (body.AsSpan().IndexOfAnyExcept((byte)0)>=0 || s.ExpertShop==null || s.Selected==null) return;
        s.ExpertShop=null;
        byte[] notice=BitConverter.GetBytes((ushort)s.Selected.Id);
        await SendAsync(stream,s,0,526,notice,"expert-shop-closed526");
        foreach(var viewer in _online.Values.Distinct().Where(v=>SharesTown(s,v)))
            await SendToSessionAsync(viewer,0,526,notice,"expert-shop-peer-closed526");
    }

    private async Task EnterExpertShopAsync(Stream stream,GameSession s,byte[] body)
    {
        // Self-machine disassembly already has an atomic C26 path. Do not
        // quote a different owner until the two-character fee transaction exists.
        if(body.Length==2 && s.Selected is {} row && CurrentPlayer(s) && s.Phase=="Town" &&
           BinaryPrimitives.ReadUInt16LittleEndian(body)==(ushort)row.Id &&
           s.ExpertShop is {Kind:0} shop && shop.Town==s.Town && shop.Area==s.Area &&
           ExpertJobs.State(row)?["durability"]?.GetValue<int>() is >0 and var durability)
        {
            await SendAsync(stream,s,1,591,shop.Enter((uint)durability),"expert-shop-self-enter591");
            return;
        }
        await SendAsync(stream,s,1,591,Packets.Fail(20),"expert-shop-target-rejected591");
    }
}
