namespace Content.Server._RedStar.CorrectionalLabor;

/// <summary>
/// Lives on the station entity so replacing the collection point cannot reset payouts.
/// </summary>
[RegisterComponent]
public sealed partial class CorrectionalLaborLedgerComponent : Component
{
    [DataField]
    public HashSet<uint> Completed = new();
    // Only the station that issued the paperwork can credit it.
    public readonly Dictionary<uint, CorrectionalLaborOrder> Orders = new();
}

public sealed class CorrectionalLaborOrder
{
    public EntityUid Worker;
    public TimeSpan ReissueAt;
    public readonly List<(EntityUid Request, EntityUid Receipt)> Pairs = new();
    public bool Ready;
}
