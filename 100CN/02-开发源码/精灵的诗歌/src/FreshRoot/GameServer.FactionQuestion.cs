#nullable enable
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace FreshRoot;

public sealed partial class GameServer
{
    // Current version already identifies these two native question callbacks
    // in C33 and expects NPC331 at Jelva 22/3. No new opcode/coordinates.
    private bool AtFactionQuestion(GameSession s)
        =>CurrentPlayer(s) && s.Phase=="Town" && s.Town==22 && s.Area==3;

    private async Task HandleFactionQuestionAsync(Stream stream,GameSession s,ushort question,byte[] body)
    {
        if(body.Length!=6 || body[4]!=0 || !AtFactionQuestion(s) ||
           s.Selected is not {} row || _store.ChooseFactionQuestion(row,question,body[5]) is not {} saved)
        {
            await SendAsync(stream,s,1,33,Packets.Fail(7),"faction-question-rejected33");
            return;
        }
        if(saved!=row)ApplyTicketRow(s,saved);
        var ack=new List<byte>{1};
        Wire.PutU16(ack,question);Wire.PutU32(ack,0);
        await SendAsync(stream,s,1,33,ack.ToArray(),"faction-question33");
        await SendAsync(stream,s,0,561,Packets.ActiveQuestList(
            QuestCatalog.EffectiveAccepted(saved,s.AcceptedQuests),saved),"faction-question561");
        // The normal C34 alone owns the ordinary reward/complete transaction.
    }
}
