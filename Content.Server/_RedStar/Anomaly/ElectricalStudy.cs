// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Tesla.Components;
using Content.Shared._RedStar.Anomaly;
using Content.Shared.Anomaly.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server.Anomaly.Effects;

public enum StudyPhase : byte
{
    Idle, Baseline, Control, Checkup, Trial, FinalExam, Complete, Withdrawn
}

public readonly record struct CoilReading(float Joules, float Capacity, float Cost, int Number);

[RegisterComponent]
public sealed partial class ElectricalStudyComponent : Component
{
    public EntityUid? Action;
    public StudyPhase Phase;
    public EntityUid? Coil;
    public EntityUid? Observer;
    public FixedPoint2 Baseline;
    public bool Worsened;
    public CoilReading? Control;
    public CoilReading? Trial;

    public void AppendReadout(FormattedMessage message)
    {
        message.PushNewline();
        message.AddMarkupOrThrow("[color=#80d4f7]" + Loc.GetString("sym-study-title") + "[/color]");
        message.PushNewline();
        message.AddText(Loc.GetString(Phase switch
        {
            StudyPhase.Baseline => "sym-study-baseline",
            StudyPhase.Control => "sym-study-control",
            StudyPhase.Checkup when Worsened => "sym-study-treat",
            StudyPhase.Checkup => "sym-study-exam",
            StudyPhase.Trial => "sym-study-trial",
            StudyPhase.FinalExam => "sym-study-exam",
            StudyPhase.Complete when Worsened => "sym-study-adverse",
            StudyPhase.Complete => "sym-study-complete",
            StudyPhase.Withdrawn => "sym-study-stop",
            _ => "sym-study-idle",
        }));
        if (Phase is StudyPhase.Control or StudyPhase.Trial)
        {
            message.PushNewline();
            message.AddText(Loc.GetString(Observer == null ? "sym-study-scan" : "sym-study-armed"));
        }
        if (Control is { } a)
            AddReading(message, "sym-study-a", a);
        if (Trial is { } b)
            AddReading(message, "sym-study-b", b);
        message.PushNewline();
    }

    private static void AddReading(FormattedMessage message, string title, CoilReading sample)
    {
        message.PushNewline();
        message.AddText(Loc.GetString(title) + " " + Loc.GetString("sym-study-result",
            ("number", sample.Number), ("gain", (sample.Joules / 1000).ToString("0.##")),
            ("room", (sample.Capacity / 1000).ToString("0.##")), ("cost", (sample.Cost * 100).ToString("0.##"))));
    }
}

[ByRefEvent]
public readonly record struct StudyChangedEvent(EntityUid Patient);

[ByRefEvent]
public readonly record struct StudyScanEvent(EntityUid User);

public sealed partial class InnerBodyAnomalySystem
{
    [Dependency] private EntityLookupSystem _studyLookup = default!;
    [Dependency] private SharedTransformSystem _studyTransform = default!;
    [Dependency] private SharedBatterySystem _studyBattery = default!;
    [Dependency] private DamageableSystem _studyDamage = default!;
    private static readonly EntProtoId StudyAction = "ActionElectricalStudy";

    private void StudyChanged(EntityUid patient)
    {
        var changed = new StudyChangedEvent(patient);
        RaiseLocalEvent(ref changed);
    }

    private bool CanStudy(EntityUid patient) =>
        _mobs.IsAlive(patient) && !HasComp<AnomalySupercriticalComponent>(patient) &&
        TryComp<AnomalyComponent>(patient, out var anomaly) && !anomaly.Ending;

    [SubscribeLocalEvent]
    private void OnStudyConsent(Entity<ElectricalStudyComponent> ent, ref ElectricalStudyEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !CanStudy(ent) ||
            ent.Comp.Phase is StudyPhase.Complete or StudyPhase.Withdrawn)
            return;

        args.Handled = true;
        var start = ent.Comp.Phase == StudyPhase.Idle;
        ent.Comp.Phase = start ? StudyPhase.Baseline : StudyPhase.Withdrawn;
        ent.Comp.Observer = null;
        ent.Comp.Coil = null;
        if (!start)
            FinishStudy(ent);
        _popup.PopupEntity(Loc.GetString(start ? "sym-study-baseline" : "sym-study-stop"), ent, ent);
        StudyChanged(ent);
    }

    private void FinishStudy(Entity<ElectricalStudyComponent> ent)
    {
        _actions.RemoveAction(ent.Owner, ent.Comp.Action);
        ent.Comp.Action = null;
        ent.Comp.Observer = null;
        ent.Comp.Coil = null;
    }

    [SubscribeLocalEvent]
    private void OnStudyExam(Entity<ElectricalStudyComponent> ent, ref SymbiosisExamEvent args)
    {
        var study = ent.Comp;
        if (args.User == ent.Owner || !CanStudy(ent) || !_mobs.IsAlive(args.User) ||
            study.Phase is not (StudyPhase.Baseline or StudyPhase.Checkup or StudyPhase.FinalExam))
            return;

        var damage = _studyDamage.GetTotalDamage(ent.Owner);
        if (study.Phase == StudyPhase.Baseline)
            study.Baseline = damage;
        study.Worsened = damage > study.Baseline;
        study.Phase = study.Phase switch
        {
            StudyPhase.Baseline => StudyPhase.Control,
            StudyPhase.Checkup when study.Worsened => StudyPhase.Checkup,
            StudyPhase.Checkup => StudyPhase.Trial,
            _ => StudyPhase.Complete,
        };
        if (study.Phase == StudyPhase.Complete)
            FinishStudy(ent);
        var msg = Loc.GetString(study.Worsened ? "sym-study-worse" : "sym-study-stable");
        _popup.PopupEntity(msg, ent, args.User);
        _popup.PopupEntity(msg, ent, ent);
        StudyChanged(ent);
    }

    // Only one anchored coil in the measurement zone. Never select another coil for the second reading.
    private EntityUid? FindCoil(EntityUid patient)
    {
        var origin = _studyTransform.GetMapCoordinates(patient);
        EntityUid? found = null;
        foreach (var coil in _studyLookup.GetEntitiesInRange<TeslaCoilComponent>(origin, 4f))
        {
            if (!Transform(coil).Anchored || !origin.InRange(_studyTransform.GetMapCoordinates(coil), 4f))
                continue;
            if (found != null)
                return null;
            found = coil.Owner;
        }
        return found;
    }

    [SubscribeLocalEvent]
    private void OnStudyScan(Entity<ElectricalStudyComponent> ent, ref StudyScanEvent args)
    {
        var study = ent.Comp;
        if (args.User == ent.Owner || !CanStudy(ent) || !_mobs.IsAlive(args.User) ||
            study.Phase is not (StudyPhase.Control or StudyPhase.Trial))
            return;

        if (FindCoil(ent) is not { } coil || study.Coil != null && study.Coil != coil)
        {
            RejectStudyScan(ent, args.User, "sym-study-coil");
            return;
        }

        var battery = _studyBattery.GetCharge(coil);
        var anomaly = Comp<AnomalyComponent>(ent);
        var control = study.Phase == StudyPhase.Control;
        var error = _studyDamage.GetTotalDamage(ent.Owner) > study.Baseline ? "sym-study-worse"
            : battery.Charge >= battery.MaxCharge ? "sym-study-full"
            : control == SymbiosisComponent.InResonance(anomaly.Severity, anomaly.Stability)
                ? control ? "sym-study-control" : "sym-study-trial"
                : null;
        if (error != null)
        {
            RejectStudyScan(ent, args.User, error);
            return;
        }

        if (study.Observer is { } observer && observer != args.User && Exists(observer) &&
            _mobs.IsAlive(observer) &&
            _studyTransform.GetMapCoordinates(ent).InRange(_studyTransform.GetMapCoordinates(observer), 5f))
            return;

        study.Coil = coil;
        study.Observer = args.User;
        _popup.PopupEntity(Loc.GetString("sym-study-armed"), ent, ent);
        StudyChanged(ent);
    }

    private void RejectStudyScan(Entity<ElectricalStudyComponent> ent, EntityUid user, string reason)
    {
        // Keep the original coil for comparison, but never leave a failed scan armed.
        ent.Comp.Observer = null;
        var message = Loc.GetString(reason);
        _popup.PopupEntity(message, ent, user);
        _popup.PopupEntity(message, ent, ent);
        StudyChanged(ent);
    }

    // Bracket the existing manual pulse. The coil, its hit chance and energy transfer are unmodified.
    private void StudyPulse(Entity<AnomalyComponent> ent, ElectricalStudyComponent study)
    {
        if (study.Observer is not { } user || !CanStudy(ent) ||
            study.Phase is not (StudyPhase.Control or StudyPhase.Trial))
        {
            _anomaly.DoAnomalyPulse(ent, ent.Comp);
            return;
        }

        var patient = ent.Owner;
        var control = study.Phase == StudyPhase.Control;
        var link = Comp<SymbiosisComponent>(patient);
        var aligned = SymbiosisComponent.InResonance(ent.Comp.Severity, ent.Comp.Stability);
        var count = link.PulseCount;
        var coil = study.Coil;
        study.Observer = null;
        var valid = Exists(user) && _mobs.IsAlive(user) &&
            _studyTransform.GetMapCoordinates(patient).InRange(_studyTransform.GetMapCoordinates(user), 5f) &&
            coil != null && FindCoil(patient) == coil && control != aligned &&
            _studyDamage.GetTotalDamage(patient) <= study.Baseline;
        var before = valid ? _studyBattery.GetCharge(coil!.Value) : default;

        _anomaly.DoAnomalyPulse(patient, ent.Comp);
        if (ent.Comp.Ending || !CanStudy(patient) || link.PulseCount != count + 1)
            return;

        if (!valid || before.MaxCharge <= before.Charge || !Exists(coil))
        {
            _popup.PopupEntity(Loc.GetString("sym-study-missed"), patient, patient);
            StudyChanged(patient);
            return;
        }

        var gain = _studyBattery.GetCharge(coil!.Value).Charge - before.Charge;
        var reading = new CoilReading(gain, before.MaxCharge - before.Charge, link.LastCost, link.PulseCount);
        if (control)
            study.Control = reading;
        else
            study.Trial = reading;
        study.Phase = control ? StudyPhase.Checkup : StudyPhase.FinalExam;
        _popup.PopupEntity(Loc.GetString("sym-study-exam"), patient, patient);
        StudyChanged(patient);
    }
}
