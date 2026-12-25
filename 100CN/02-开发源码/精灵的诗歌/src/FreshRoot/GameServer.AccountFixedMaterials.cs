#nullable enable
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    // Called inside the existing native command gate. A simultaneous
    // ordinary role update or retired session cannot be overwritten.
    private async Task RefreshLiveFixedMaterialViewAsync(GameSession target)
    {
        if(!CurrentPlayer(target)||target.Selected is not {} expected)return;
        var refresh=_store.RefreshFixedMaterialView(expected);
        if(refresh is not {} current || !CurrentPlayer(target) ||
            !ReferenceEquals(Interlocked.CompareExchange(ref target.Selected,current.Row,expected),expected))
            return;
        var roster=target.Roster;
        int index=roster.FindIndex(row=>row.Id==expected.Id&&row.AccountId==expected.AccountId);
        if(index>=0&&ReferenceEquals(target.Selected,current.Row))
        {
            var copy=roster.ToList();copy[index]=current.Row;
            Interlocked.CompareExchange(ref target.Roster,copy,roster);
        }
        foreach(var change in current.Changes)
        {
            if(!CurrentPlayer(target)||!ReferenceEquals(target.Selected,current.Row))return;
            await SendToSessionAsync(target,0,14,Packets.UpdateItem14(change.Slot,change.Item,change.Count),
                "account-fixed-materials-absolute14");
        }
    }

    private async Task RefreshLiveAccountFixedMaterialsAsync(string account)
    {
        foreach(var target in _online.Values)
            if(string.Equals(target.Account,account,StringComparison.Ordinal)&&CurrentPlayer(target))
                await RefreshLiveFixedMaterialViewAsync(target);
    }
}
