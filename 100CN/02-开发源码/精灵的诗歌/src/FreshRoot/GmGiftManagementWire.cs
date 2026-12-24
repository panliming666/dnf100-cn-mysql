#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using P=FreshRoot.GiteeLoginGiftPlanner;

namespace FreshRoot;

// The new browser API has its own narrow DTO; old GM dispatch remains
// unchanged. It never accepts a role/account, a receipt key or a grant call.
internal static class GmGiftManagementWire
{
    internal const string ReadOperation="gift-campaigns-read";
    internal const string SaveOperation="gift-campaigns-save";
    internal static readonly JsonSerializerOptions Json=new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive=false,
        UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters=true,
        NumberHandling=JsonNumberHandling.Strict
    };

    internal sealed record Change(long Revision,P.Activity Campaign,bool ConfirmActive);

    internal static bool IsOperation(string operation)=>operation is ReadOperation or SaveOperation;
    internal static bool Enabled(RemoteServerConfig config)=>config.Enabled&&config.GmEnabled&&config.GmGiftCampaignsEnabled;

    private static void Unique(JsonElement value)
    {
        if(value.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in value.EnumerateObject())
            {
                if(!names.Add(property.Name))throw new InvalidDataException("赠送设置字段重复。");
                Unique(property.Value);
            }
        }
        else if(value.ValueKind==JsonValueKind.Array)
            foreach(var item in value.EnumerateArray())Unique(item);
    }

    private static void Shape(JsonElement value,string[] required,string[]? optional=null)
    {
        if(value.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("赠送设置必须为 JSON 对象。");
        var allowed=new HashSet<string>(required,StringComparer.Ordinal);
        if(optional!=null)allowed.UnionWith(optional);
        if(value.EnumerateObject().Any(p=>!allowed.Contains(p.Name))||required.Any(name=>!value.TryGetProperty(name,out _)))
            throw new InvalidDataException("赠送设置缺少必需字段或含未支持字段。");
    }

    internal static void RequireEmptyRead(JsonElement value)
    {
        Unique(value);Shape(value,[]);
    }

    private static DateTimeOffset? Time(JsonElement value,string name)
    {
        if(!value.TryGetProperty(name,out var date)||date.ValueKind==JsonValueKind.Null)return null;
        if(date.ValueKind!=JsonValueKind.String)throw new InvalidDataException("赠送日期必须为含时区的 ISO 时间。");
        string t=date.GetString()??"";
        bool explicitOffset=t.EndsWith("Z",StringComparison.Ordinal)||
            (t.Length>=6&&(t[^6]=='+'||t[^6]=='-')&&t[^3]==':');
        if(!explicitOffset||!date.TryGetDateTimeOffset(out var parsed))
            throw new InvalidDataException("赠送日期必须为含时区的 ISO 时间。");
        return parsed;
    }

    internal static Change Parse(JsonElement payload,DateTimeOffset trustedNow)
    {
        try
        {
            Unique(payload);Shape(payload,["revision","campaign","confirmActive"]);
            long revision=payload.GetProperty("revision").GetInt64();
            bool confirm=payload.GetProperty("confirmActive").GetBoolean();
            var c=payload.GetProperty("campaign");
            Shape(c,["id","name","enabled","claimScope","newCharacterGift","existingCharacterGift"],["startUtc","endUtc"]);
            long id=c.GetProperty("id").GetInt64();
            string name=c.GetProperty("name").GetString()??"";
            bool enabled=c.GetProperty("enabled").GetBoolean();
            int scopeValue=c.GetProperty("claimScope").GetInt32();
            if(revision<0||id<0||string.IsNullOrWhiteSpace(name)||name.Length>60||name.Any(char.IsControl)||
               scopeValue is not (0 or 1))
                throw new InvalidDataException("赠送活动字段无效。");
            var window=P.PrepareWindow(Time(c,"startUtc"),Time(c,"endUtc"),trustedNow)
                ??throw new InvalidDataException("赠送结束时间必须晚于开始时间。");
            P.Gift ReadGift(string name)
            {
                var gift=c.GetProperty(name).Deserialize<P.Gift>(Json)
                    ??throw new InvalidDataException("需要新老角色两个赠送模板。");
                if(gift.Attachments==null||gift.Attachments.Count>30)
                    throw new InvalidDataException("赠送附件列表超过三十格或无效。");
                return gift;
            }
            return new Change(revision,new P.Activity(id,name,enabled,window.StartUtc,window.EndUtc,
                (P.Scope)scopeValue,ReadGift("newCharacterGift"),ReadGift("existingCharacterGift")),confirm);
        }
        catch(Exception ex)when(ex is JsonException or InvalidOperationException or FormatException or OverflowException)
        {throw new InvalidDataException("赠送设置 JSON 类型或数值无效。",ex);}
    }
}
