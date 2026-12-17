namespace Content.Server._RedStar.CorrectionalLabor;

/// <summary>
/// Lives on the station entity so replacing the collection point cannot reset payouts.
/// </summary>
[RegisterComponent]
public sealed partial class CorrectionalLaborLedgerComponent : Component
{
    [DataField]
    public HashSet<uint> Completed = new();
}
