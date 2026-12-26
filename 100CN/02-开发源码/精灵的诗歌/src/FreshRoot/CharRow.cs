namespace FreshRoot;

public sealed record CharRow(int Id, string AccountId, int Slot, string Name, int Level, int Job, string StateJson)
{
    // Selection-screen favorites are placement metadata, not inventory or character state.
    // Old MySQL snapshots omit this property and therefore retain their ordinary-list placement.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public byte FavoriteSlot { get; init; }
}
