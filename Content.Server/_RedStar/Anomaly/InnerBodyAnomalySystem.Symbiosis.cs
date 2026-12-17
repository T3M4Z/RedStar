// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._RedStar.Anomaly;
using Content.Shared._Trauma.Common.Body;
using Content.Shared.Actions;
using Content.Shared.Anomaly.Components;
using Content.Shared.Body;
using Content.Shared.Body.Components;
using Content.Shared.Database;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Anomaly.Effects;

public sealed partial class InnerBodyAnomalySystem
{
    [Dependency] private BodySystem _organs = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private MobStateSystem _mobs = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    private static readonly EntProtoId DampenAction = "ActionDampenSymbiosis";
    private static readonly ProtoId<OrganCategoryPrototype> Brain = "Brain";
    private static readonly ProtoId<OrganCategoryPrototype> Head = "Head";

    // Reuse both halves of the trap definition, including species overlays and sounds.
    // Avoid profiles that generate harvestable entities, terrain or additional creatures.
    private static readonly EntProtoId[] InducedProfiles =
        ["AnomalyTrapElectricity", "AnomalyTrapIce", "AnomalyTrapPyroclastic"];

    [SubscribeLocalEvent]
    private void OnInduce(Entity<SymbiosisInducerComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        if (!TryStartSymbiosis(args.User, ent, args.User))
            _popup.PopupEntity(Loc.GetString("symbiosis-incompatible"), args.User, args.User);
    }

    [SubscribeLocalEvent]
    private void OnImplant(Entity<AnomalyCoreComponent> ent, ref ImplantAnomalyCoreEvent args)
    {
        if (_organs.GetOrgan(args.Patient, Head) != args.Head ||
            !TryStartSymbiosis(args.Patient, ent, args.Surgeon))
        {
            _popup.PopupEntity(Loc.GetString("symbiosis-incompatible"), args.Patient, args.Surgeon);
            return;
        }

        args.Success = true;
    }

    private bool TryStartSymbiosis(EntityUid patient, EntityUid source, EntityUid user)
    {
        if (TerminatingOrDeleted(patient) || TerminatingOrDeleted(source) ||
            EntityManager.IsQueuedForDeletion(source) || EntityManager.IsQueuedForDeletion(patient) ||
            _hands.GetActiveItemOrSelf(user) != source ||
            !HasComp<HumanoidProfileComponent>(patient) || !_mobs.IsAlive(patient) ||
            !_mind.TryGetMind(patient, out _, out _) ||
            _organs.GetOrgan(patient, Brain) is not { } brain || !HasComp<BrainComponent>(brain) ||
            !HasComp<EnabledOrganComponent>(brain) ||
            _organs.GetOrgan(patient, Head) is not { } head ||
            HasComp<AnomalyComponent>(patient) || HasComp<InnerBodyAnomalyComponent>(patient) ||
            HasComp<SymbiosisComponent>(patient) || HasComp<AnomalySupercriticalComponent>(patient))
            return false;

        EntProtoId? profile;
        var implanted = TryComp<AnomalyCoreComponent>(source, out var core);
        if (implanted)
        {
            if (core!.IsDecayed || core.DecayMoment <= _timing.CurTime || patient == user)
                return false;

            profile = MetaData(source).EntityPrototype?.ID switch
            {
                "AnomalyCoreElectricity" => "AnomalyTrapElectricity",
                "AnomalyCorePyroclastic" => "AnomalyTrapPyroclastic",
                "AnomalyCoreIce" => "AnomalyTrapIce",
                "AnomalyCoreBluespace" => "AnomalyTrapBluespace",
                "AnomalyCoreGravity" => "AnomalyTrapGravity",
                _ => null,
            };
        }
        else
        {
            if (patient != user || !HasComp<SymbiosisInducerComponent>(source))
                return false;

            profile = _random.Pick(InducedProfiles);
        }

        if (!ProtoMan.Resolve(profile, out var trap) ||
            !trap.TryComp<InnerBodyAnomalyInjectorComponent>(out var injector, Factory) ||
            !injector.InjectionComponents.TryGetValue("InnerBodyAnomaly", out var entry) ||
            entry.Component is not InnerBodyAnomalyComponent inner ||
            !ProtoMan.Resolve(inner.InjectionProto, out var effects))
            return false;

        // AddComponents normally overwrites existing components. Removal would then strip
        // unrelated actions, lights or effects that belonged to the patient before surgery.
        foreach (var effect in effects.Components.Values)
        {
            var type = effect.Component.GetType();
            if (type != typeof(MetaDataComponent) && type != typeof(TransformComponent) &&
                HasComp(patient, type))
                return false;
        }

        var link = AddComp<SymbiosisComponent>(patient);
        link.Implanted = implanted;
        link.Profile = trap.ID.ToString();
        link.Head = head;
        link.Brain = brain;
        QueueDel(source);
        EntityManager.AddComponents(patient, injector.InjectionComponents);
        var anomaly = Comp<AnomalyComponent>(patient);
        anomaly.MinPointsPerSecond = 0;
        anomaly.MaxPointsPerSecond = implanted ? 30 : 0;
        anomaly.MinPulseLength = TimeSpan.FromSeconds(45);
        anomaly.MaxPulseLength = TimeSpan.FromSeconds(90);
        _anomaly.RefreshPulseTimer(patient, anomaly);
        Dirty(patient, anomaly);
        link.DampenAction = _actions.AddAction(patient, DampenAction);
        if (implanted && link.Profile == "AnomalyTrapElectricity")
            AddComp<ElectricalStudyComponent>(patient).Action = _actions.AddAction(patient, StudyAction);
        _adminLog.Add(LogType.Anomaly, LogImpact.High,
            $"{ToPrettyString(user)} started {trap.ID} symbiosis on {ToPrettyString(patient)} with {ToPrettyString(source)}.");
        return true;
    }

    [SubscribeLocalEvent]
    private void OnDampen(Entity<SymbiosisComponent> ent, ref DampenSymbiosisEvent args)
    {
        if (args.Handled || args.Performer != ent.Owner || !_mobs.IsAlive(ent) ||
            !TryComp<AnomalyComponent>(ent, out var anomaly) || anomaly.Ending ||
            HasComp<AnomalySupercriticalComponent>(ent))
            return;

        args.Handled = true;
        _anomaly.ChangeAnomalySeverity(ent, -0.1f, anomaly);
        _anomaly.ChangeAnomalyStability(ent, -0.2f, anomaly);
        var remaining = (int) MathF.Ceiling(Math.Max(0f, anomaly.Health - 0.25f) * 100);
        _popup.PopupEntity(Loc.GetString("symbiosis-dampened") + " " +
            Loc.GetString("symbiosis-host-reserve", ("reserve", remaining)), ent, ent);
        _anomaly.ChangeAnomalyHealth(ent, -0.25f, anomaly);
    }

    [SubscribeLocalEvent]
    private void OnBrainDisabled(Entity<BrainComponent> ent, ref OrganDisabledEvent args)
    {
        if (!TerminatingOrDeleted(args.Body) && TryComp<SymbiosisComponent>(args.Body, out var link) &&
            link.Brain == ent.Owner)
            _anomaly.EndAnomaly(args.Body);
    }

    [SubscribeLocalEvent]
    private void OnOrganRemoved(Entity<SymbiosisComponent> ent, ref OrganRemovedFromEvent args)
    {
        if (!TerminatingOrDeleted(ent) && (args.Organ.Owner == ent.Comp.Head || args.Organ.Owner == ent.Comp.Brain))
            _anomaly.EndAnomaly(ent);
    }

    [SubscribeLocalEvent]
    private void OnLinkEnd(Entity<SymbiosisComponent> ent, ref AnomalyShutdownEvent args)
    {
        if (!TerminatingOrDeleted(ent))
        {
            _actions.RemoveAction(ent.Owner, ent.Comp.DampenAction);
            if (TryComp<ElectricalStudyComponent>(ent, out var study))
            {
                _actions.RemoveAction(ent.Owner, study.Action);
                RemCompDeferred<ElectricalStudyComponent>(ent);
            }
            RemCompDeferred<SymbiosisComponent>(ent);
        }
    }
}
