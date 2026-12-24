#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FreshRoot;

public sealed partial class CharStore
{
    // C20 pet list7/category6/order0: compact actual creature/egg positions
    // in their old slot order. Gear, food and worn pets have separate slots.
    // Keep extended rows anchored; reject unknown templates. Never infer
    // their lock/detail semantics or rebuild a pet from its template number.
    private static readonly HashSet<string> NativePetRowFields=new(StringComparer.Ordinal)
    {
        "Slot","Item","Serial","Name","Level","Exp","Satiety","EnchantCard",
        "EnchantStage","ExpHundredths"
    };

    internal static string? PlanPetInventorySort(CharRow row)
    {
        if(row==null)return null;
        try
        {
            var root=JsonNode.Parse(row.StateJson) as JsonObject;
            if(root==null)return null;
            // Current storage has only these pet-specific root keys. Unknown
            // slot-scoped protection/reference maps are not ours to rewrite.
            if(root.Any(p=>p.Key.StartsWith("pet",StringComparison.OrdinalIgnoreCase) &&
                p.Key is not ("pet_inventory" or "pet_quest_serial" or "pet_supply_until")))return null;
            if(!root.ContainsKey("pet_inventory"))return row.StateJson;
            if(root["pet_inventory"] is not JsonArray raw)return null;
            var pets=PetInventory.Read(row);
            if(raw.Count!=pets.Count)return null;
            // Reuse the existing complete native inventory validation. Do not
            // use the reserialized output, which would discard unknown fields.
            _=PetInventory.Write(row.StateJson,pets);
            var movable=new List<PetItem>();
            var anchored=new HashSet<int>();
            for(int i=0;i<pets.Count;i++)
            {
                var pet=pets[i];
                if(raw[i] is not JsonObject record ||
                    record["Slot"] is not JsonValue pos || !pos.TryGetValue<int>(out int slot) || slot!=pet.Slot ||
                    record["Item"] is not JsonValue item || !item.TryGetValue<uint>(out uint id) || id!=pet.Item ||
                    record["Serial"] is not JsonValue serial || !serial.TryGetValue<uint>(out uint uid) || uid!=pet.Serial)
                    return null;
                if(slot is <0 or >159)continue;
                if(!PetProgress.Known(pet.Item) || ModCatalog.Data.Pets.ContainsKey(pet.Item))return null;
                if(record.Any(p=>!NativePetRowFields.Contains(p.Key)))
                {
                    // Includes older imported lock/detail fields. Leave the
                    // complete original row in place; it occupies this slot.
                    anchored.Add(slot);
                    continue;
                }
                movable.Add(pet);
            }
            var free=Enumerable.Range(0,160).Where(slot=>!anchored.Contains(slot)).ToArray();
            var mapping=movable.OrderBy(p=>p.Slot).Select((pet,i)=>(pet.Slot,To:free[i]))
                .ToDictionary(p=>p.Slot,p=>p.To);
            if(mapping.All(p=>p.Key==p.Value))return row.StateJson;

            if(SkillSwitchCN.Has(row))
            {
                // Preserve raw registration fields. Rebind only an exact
                // existing pet by the original template AND serial+slot.
                var registration=SkillSwitchCN.Read(row);
                if(registration==null || root[SkillSwitchCN.Key] is not JsonObject stored ||
                    stored["Parts"] is not JsonArray parts || parts.Count!=registration.Parts.Length)return null;
                for(int i=0;i<registration.Parts.Length;i++)
                {
                    var part=registration.Parts[i];
                    if(part.List!=7)continue;
                    if(part.Slot>=160 || part.Target!=26 ||
                        !pets.Any(p=>p.Slot==part.Slot && p.Item==part.Item && p.Serial==part.Mark))
                        return null;
                    if(mapping.TryGetValue(part.Slot,out int to) && to!=part.Slot)
                    {
                        if(parts[i] is not JsonObject rawPart ||
                            rawPart["Slot"] is not JsonValue rawSlot ||
                            !rawSlot.TryGetValue<ushort>(out var original) || original!=part.Slot)
                            return null;
                        rawPart["Slot"]=checked((ushort)to);
                    }
                }
            }
            for(int i=0;i<pets.Count;i++)
                if(mapping.TryGetValue(pets[i].Slot,out int to) && to!=pets[i].Slot)
                    raw[i]!["Slot"]=to;

            string state=root.ToJsonString();
            var planned=row with {StateJson=state};
            var expected=pets.Select(p=>mapping.TryGetValue(p.Slot,out int to)?p with {Slot=to}:p).ToArray();
            if(!PetInventory.Read(planned).SequenceEqual(expected))return null;
            _=PetInventory.Write(state,expected);
            return state;
        }
        catch(Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException or InvalidDataException or OverflowException or FormatException)
        {
            return null;
        }
    }

}
