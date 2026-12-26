using System;
using System.IO;
using System.Text.Json;

namespace FreshRoot;

internal sealed record ClientViewSettings(long Revision=0,bool HideStory=true);
public sealed partial class CharStore
{
    internal ClientViewSettings ClientViews()=>ReadNativeDocument("client-view-settings") is {} bytes?
        JsonSerializer.Deserialize<ClientViewSettings>(bytes)??throw new InvalidDataException("显示设置数据异常。"):new();
    internal ClientViewSettings SaveClientViews(ClientViewSettings request)
    {
        lock(_gate)
        {
            var before=ClientViews();if(request.Revision!=before.Revision)throw new InvalidDataException("显示设置已更新，请重新读取。");
            var next=request with{Revision=checked(before.Revision+1)};
            SaveNativeDocument("client-view-settings",JsonSerializer.SerializeToUtf8Bytes(next));return next;
        }
    }
    internal uint StoryLevel(CharRow row)=>ClientViews().HideStory?(uint)row.Level:
        Math.Min((uint)row.Level,ReadNativeOptions(row.AccountId).Character(row.Id).StoryLevel);
}
