using Robust.Shared.Serialization;

namespace Content.Shared._RedStar.CorrectionalLabor;

[Serializable, NetSerializable]
public enum PrisonUiKey : byte
{
    Main,
}

public enum PrisonDevice : byte
{
    Recycler,
    Terminal,
    Desk,
    Shop,
    Staff,
    Heater,
}

[Serializable, NetSerializable]
public sealed class PrisonRequest(int ticket = 0, int index = -1) : BoundUserInterfaceMessage
{
    public readonly int Ticket = ticket;
    public readonly int Index = index;
}

[Serializable, NetSerializable]
public sealed class PrisonRow(string text, string? icon, bool enabled)
{
    public readonly string Text = text;
    public readonly string? Icon = icon;
    public readonly bool Enabled = enabled;
}

[Serializable, NetSerializable]
public sealed class PrisonPage(int ticket) : BoundUserInterfaceMessage
{
    public readonly int Ticket = ticket;
    public string Summary = string.Empty;
    public string Details = string.Empty;
    public readonly List<PrisonRow> Rows = new();
}
