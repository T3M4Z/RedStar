// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;

namespace Content.Shared._RedStar.Anomaly;

/// <summary>Server-side bookkeeping. The anomaly itself owns health, particles and pulse timing.</summary>
[RegisterComponent]
public sealed partial class SymbiosisComponent : Component
{
    public bool Implanted;
    public string Profile = string.Empty;
    public EntityUid? DampenAction;
    public EntityUid Brain;
    public EntityUid Head;
    public int LastPercent = -1;
    public int LastHalfUnits = -1;
    public int PulseCount;
    public float LastCost;
    public float PulseCost(bool resonant) => resonant ? BaseCost / 2 : BaseCost;
    public float BaseCost => Implanted ? 0.125f : 0.25f;

    // Sample before random pulse drift, so the scientist can predict the cost.
    public static bool InResonance(float severity, float instability)
        => severity is >= 0.4f and <= 0.7f && instability is >= 0.25f and <= 0.5f;
}

[RegisterComponent]
public sealed partial class SymbiosisInducerComponent : Component;

public sealed partial class DampenSymbiosisEvent : InstantActionEvent;

public sealed partial class ElectricalStudyEvent : InstantActionEvent;

[ByRefEvent]
public readonly record struct SymbiosisExamEvent(EntityUid User);
