namespace Content.Server._RedStar.CorrectionalLabor;

/// <summary>
/// Lives on the station entity so replacing the collection point cannot reset payouts.
/// </summary>
[RegisterComponent]
public sealed partial class CorrectionalLaborLedgerComponent : Component
{
    // Only the active detention owns papers and staff commitments.
    public readonly Dictionary<uint, CorrectionalLaborOrder> Orders = new();
    public readonly Dictionary<string, PrisonAccount> Accounts = new();
}

public sealed class PrisonAccount
{
    // Only sandbox accounts track exact, non-stackable issues for reset.
    public HashSet<EntityUid>? LabItems;
    public int Balance;
    public bool Filed;
    public bool Recycled;
    public bool EscortDelivered;
    public int Pressed;
    public bool Cheated;
    public EntityUid LoadedDie;

    public int Trust => Cheated ? 0 : (Filed ? 1 : 0) + (Recycled ? 1 : 0);
}

public sealed class CorrectionalLaborOrder(string dna, PrisonAccount account)
{
    public readonly string Dna = dna;
    public readonly PrisonAccount Account = account;
    public EntityUid Worker;
    public TimeSpan ReissueAt;
    public readonly List<(EntityUid Request, EntityUid Receipt)> Pairs = new();
    public EntityUid Sponsor;
    public EntityUid Escort;
    public bool ContractCompleted;
    public bool ReviewRequested;
    public bool Accepted;
    public int Revision;

    public void CancelContract()
    {
        Sponsor = default;
        Escort = default;
        Accepted = false;
    }
}
