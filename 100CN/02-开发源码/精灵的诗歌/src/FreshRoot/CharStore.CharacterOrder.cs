using System;
using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace FreshRoot;

public sealed partial class CharStore
{
    internal CharacterOrderResult ChangeCharacterOrder(string account, IReadOnlyList<CharRow> expected,
        CharacterOrderRequest request, out List<CharRow> result)
    {
        lock (_gate)
        {
            result = _file.Characters.Where(r => r.AccountId == account).OrderBy(r => r.Slot).ToList();
            if (!result.SequenceEqual(expected) || CharacterOrder.Plan(result, request) is not {} planned)
                return CharacterOrderResult.Rejected;
            if (result.SequenceEqual(planned)) return CharacterOrderResult.Unchanged;
            var next = _file.StageRoster();
            var changes = planned.ToDictionary(r => r.Id);
            for (int i = 0; i < next.Characters.Count; ++i)
                if (next.Characters[i].AccountId == account && changes.TryGetValue(next.Characters[i].Id, out var changed))
                    next.Characters[i] = changed;
            try { SaveFile(next); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or DbException or InvalidOperationException)
            {
                _log.Write("character-order persistence failed: " + ex.GetType().Name);
                return CharacterOrderResult.PersistenceFailure;
            }
            result = planned;
            return CharacterOrderResult.Changed;
        }
    }
}
