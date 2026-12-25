namespace FreshRoot;

public sealed record CharRow(int Id, string AccountId, int Slot, string Name, int Level, int Job, string StateJson)
{
    // Transient authority version for the fixed-material inventory view.
    [System.Text.Json.Serialization.JsonIgnore]
    internal long? FixedMaterialRevision { get; init; }
}
