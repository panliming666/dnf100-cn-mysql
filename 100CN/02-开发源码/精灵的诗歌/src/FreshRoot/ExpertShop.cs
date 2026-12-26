using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading.Tasks;

namespace FreshRoot;

internal sealed record ExpertShop(byte Kind,byte Grade,uint Fee,ushort X,ushort Y)
{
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
        s.ExpertShop=shop;
        await SendAsync(stream,s,0,205,ExpertJobs.Details(s.Selected),"expert-shop-details205");
        await SendAsync(stream,s,1,590,Packets.Ack(),"expert-shop-open590");
    }

    private void CloseExpertShop(GameSession s,byte[] body)
    {
        // 142D517C0 emits empty C592 without entering a pending-ACK state.
        if (body.AsSpan().IndexOfAnyExcept((byte)0)<0) s.ExpertShop=null;
    }
}
