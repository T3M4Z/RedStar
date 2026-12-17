using Content.Shared._RedStar.CorrectionalLabor;

namespace Content.Server._RedStar.CorrectionalLabor;

[RegisterComponent]
public sealed partial class CorrectionalLaborStationComponent : Component
{
    [DataField]
    public PrisonDevice Device;

    // Each viewer has a private, single-use list of operations, never a shared selection.
    public readonly Dictionary<EntityUid, PrisonSession> Sessions = new();
}

public sealed class PrisonSession(int ticket)
{
    public readonly PrisonPage Page = new(ticket);
    public readonly List<PrisonChoice> Choices = new();
}

public sealed record PrisonChoice(CorrectionalLaborOrder Order, int Revision, string Label, Action? Execute);
