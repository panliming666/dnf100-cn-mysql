using System;
using System.Buffers.Binary;

namespace FreshRoot;

internal static class TownTransition
{
    internal static bool IsUnselectedDockExit(ReadOnlySpan<byte> body) =>
        body.Length>=9 && BinaryPrimitives.ReadUInt32LittleEndian(body)==uint.MaxValue-1 &&
        body[4]==254 && BinaryPrimitives.ReadUInt16LittleEndian(body[5..])==0 &&
        BinaryPrimitives.ReadUInt16LittleEndian(body[7..])==0;
}

// C623 reports the start/stop of a held key; a final coordinate may arrive
// only after key-up. Predict only the unobstructed vertical Seria doorway.
// This is never used for dungeon movement or general position authority.
internal sealed record SeriaDoorMotion(int Character,int X,int Y,int Speed,long Started)
{
    internal static SeriaDoorMotion? Read(GameSession s,ReadOnlySpan<byte> body,long now)
    {
        if (body.Length!=13 || s.Selected==null || s.Phase!="Town" || s.Town!=38 || s.Area!=1 ||
            body[4]!=2 || body[7]!=3 || body[8..].IndexOfAnyExcept((byte)0)>=0) return null;
        int x=BinaryPrimitives.ReadUInt16LittleEndian(body), y=BinaryPrimitives.ReadUInt16LittleEndian(body[2..]);
        int speed=BinaryPrimitives.ReadUInt16LittleEndian(body[5..]);
        return x is >=363 and <513 && y is >=200 and <=372 && speed is >=1 and <=1000
            ? new(s.Selected.Id,x,y,speed,now) : null;
    }
    // S100 C623 speed is scaled: the captured speed=110 vertical walks cover
    // 58/65/119 pixels in 363/401/730 ms (about 165 pixels/s), not 110.
    internal long Due => Started+(Math.Max(0,327-Y)*2000L+3*Speed-1)/(3*Speed);
    private bool Valid(GameSession s,long now) => s.Selected?.Id==Character &&
        s.Phase=="Town" && s.Town==38 && s.Area==1 && s.X==X && s.Y>=Y && s.Y<=372 &&
        now>=Started && now-Started<=4000;
    internal bool Reached(GameSession s,long now) => Valid(s,now) && now>=Due;
    internal int WaitMilliseconds(GameSession s,long now) => Valid(s,now)
        ? (int)Math.Clamp(Due-now,1,500) : 500;
}
