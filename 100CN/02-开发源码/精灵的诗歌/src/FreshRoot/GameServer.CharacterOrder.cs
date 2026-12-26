using System.IO;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    private async Task HandleCharacterOrderAsync(Stream stream, GameSession session, byte[] body)
    {
        bool success = false;
        if (session.Authed && session.Account != null && session.Selected == null && session.Phase == "CharacterList" &&
            CharacterOrderRequest.Read(body) is {} request)
        {
            if (session.CharacterOrderReplay is {} replay && replay.Sequence == session.CharacterOrderSequence &&
                replay.Account == session.Account && replay.Request == request)
                success = replay.Success;
            else
            {
                var status = _store.ChangeCharacterOrder(session.Account, session.Roster, request, out var roster);
                success = status is CharacterOrderResult.Changed or CharacterOrderResult.Unchanged;
                if (success) session.Roster = roster;
                if (status != CharacterOrderResult.PersistenceFailure)
                    session.CharacterOrderReplay = new(session.CharacterOrderSequence, session.Account, request, success);
            }
        }
        await SendAsync(stream, session, 1, 295, success ? new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }
            : new byte[] { 0, 19, 0, 0, 0, 0, 0, 0 }, "character-order295");
    }
}
