using Robust.Shared.Prototypes;
using Content.Shared._RedStar.CorrectionalLabor;

namespace Content.Server._RedStar.CorrectionalLabor;

[RegisterComponent]
public sealed partial class CorrectionalLaborStationComponent : Component
{
    [DataField]
    public PrisonDevice Device;

    // A standard collection point never dispenses construction materials.
    [DataField]
    public EntProtoId? RecoveredProduct;

    [DataField]
    public int BatchLimit;

    // Each viewer has a private, single-use list of operations, never a shared selection.
    public readonly Dictionary<EntityUid, PrisonSession> Sessions = new();
}

public sealed class PrisonSession(int ticket)
{
    public readonly PrisonPage Page = new(ticket);
    public readonly List<PrisonChoice> Choices = new();
    public (EntityUid? Bag, EntityUid? Wrapper) Materials;
}

public sealed record PrisonChoice(CorrectionalLaborOrder Order, int Revision, string Label, Action? Execute,
    EntityUid? Item);
