using Content.Server._RedStar.Beekeeping.Components;
using Content.Server._RedStar.Beekeeping.Data;
using Content.Server.NPC.HTN;
using Content.Shared._RedStar.Beekeeping;
using Content.Shared._RedStar.Beekeeping.Components;
using Content.Shared._RedStar.Beekeeping.Data;
using Content.Shared._RedStar.Beekeeping.Systems;
using Content.Shared._RedStar.Beekeeping.Visuals;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Server._RedStar.Beekeeping.Systems;

/// <summary>
/// Letting bees out: the hive's foragers and scout, an angry bee sent home, and the limits on how many are out.
/// </summary>
public sealed partial class BeeErrandSystem
{
    /// <summary>
    /// Visual flights represent workers still counted at home. If a worker becomes a guard,
    /// leaves or is taken by hand, end surplus flights without a second loss on termination.
    /// </summary>
    public void TrimForagers(BeehiveComponent hive, bool all = false)
    {
        var keep = all ? 0 : SharedBeehiveSystem.WorkersAtHome(hive);
        while (hive.Foragers.Count > keep)
        {
            var uid = hive.Foragers[^1];
            hive.Foragers.RemoveAt(hive.Foragers.Count - 1);
            if (!TerminatingOrDeleted(uid) && TryComp<BeeErrandComponent>(uid, out var errand))
            {
                errand.Ended = true;
                QueueDel(uid);
            }
        }
    }

    /// <summary>
    /// Lets out the visible foragers whose time has come.
    /// </summary>
    public void UpdatePendingForagers(Entity<BeehiveComponent> hive)
    {
        var comp = hive.Comp;
        if (comp.PendingForagers.Count == 0)
            return;

        var now = _timing.CurTime;
        TransformComponent? xform = null;
        for (var i = comp.PendingForagers.Count - 1; i >= 0; i--)
        {
            var (tray, at) = comp.PendingForagers[i];
            if (now < at)
                continue;

            // Check observers at most once and only when a flight is due.
            if (xform == null)
            {
                xform = Transform(hive);
                if (!SomeoneWatching(xform.Coordinates))
                {
                    comp.PendingForagers.Clear();
                    return;
                }
            }

            comp.PendingForagers.RemoveAt(i);

            if (!TerminatingOrDeleted(tray) && _hive.AirFor(hive, tray) == BeehivePauseReason.None)
                TrySpawnForager(hive, xform, tray);
        }
    }

    /// <summary>
    /// A forager flies out to <paramref name="target"/>, if the hive has room for one more in the air and the area is not
    /// full of bees. A meat colony's bee may go by a <paramref name="route"/> through the pipes.
    /// </summary>
    public EntityUid? TrySpawnForager(Entity<BeehiveComponent> hive,
        TransformComponent hiveXform,
        EntityUid target,
        int? limit = null,
        EntProtoId? prototype = null,
        (EntityUid Entry, EntityUid Exit)? route = null)
    {
        var comp = hive.Comp;
        comp.Foragers.RemoveAll(f => TerminatingOrDeleted(f));
        var capacity = Math.Min(limit ?? comp.MaxForagers, SharedBeehiveSystem.WorkersAtHome(comp));
        if (comp.Foragers.Count >= capacity || !AreaHasRoom(hiveXform.Coordinates))
            return null;

        if (Release(hive, hiveXform, prototype ?? comp.PollinatorPrototype, target, route) is not { } bee)
            return null;

        comp.Foragers.Add(bee);
        return bee;
    }

    /// <summary>
    /// The scout flies to the first of the trays it found and back; the hive learns all of them when it lands.
    /// </summary>
    public bool TrySpawnScout(Entity<BeehiveComponent> hive, TransformComponent hiveXform, List<EntityUid> found)
    {
        if (found.Count == 0 || _scout.ScoutFlying(hive.Comp) ||
            SharedBeehiveSystem.ScoutsAtHome(hive.Comp) <= 0 ||
            !AreaHasRoom(hiveXform.Coordinates) ||
            Release(hive, hiveXform, hive.Comp.ScoutPrototype, found[0], null, kind: BeeErrandKind.Scout) is not { } bee)
        {
            return false;
        }

        Comp<BeeErrandComponent>(bee).Found = [..found];
        hive.Comp.ScoutFlyer = bee;
        return true;
    }

    /// <summary>
    /// A bee of <paramref name="prototype"/> comes out of the hive on its errand. A prototype that names its own kind of
    /// errand keeps it; any other bee goes on a <paramref name="kind"/> errand.
    /// </summary>
    public EntityUid? Release(EntityUid hive,
        TransformComponent hiveXform,
        EntProtoId prototype,
        EntityUid? target,
        (EntityUid Entry, EntityUid Exit)? route,
        EntityCoordinates? spot = null,
        BeeErrandKind kind = BeeErrandKind.Forage)
    {
        var bee = SpawnAttachedTo(prototype, hiveXform.Coordinates);
        if (!HasComp<HTNComponent>(bee))
        {
            Log.Error($"{prototype} has no {nameof(HTNComponent)} and cannot fly an errand");
            Del(bee);
            return null;
        }

        if (!TryComp<BeeErrandComponent>(bee, out var errand))
        {
            errand = AddComp<BeeErrandComponent>(bee);
            errand.Kind = kind;
        }

        errand.Hive = hive;

        // A released bee carries its colony's traits and hive so it can be caught and analyzed like one in a hand.
        if (TryComp<BeeItemComponent>(bee, out var item) && TryComp<BeehiveComponent>(hive, out var hiveComp))
        {
            item.SourceHive = hive;
            _queen.GiveTraits((hive, hiveComp), (bee, item));
        }

        errand.Target = target;
        errand.Spot = spot;
        errand.VentEntry = route?.Entry;
        errand.VentExit = route?.Exit;
        SetSize(bee, BeeFlightSize.Growing);
        return bee;
    }

    /// <summary>
    /// Whether a player is close enough to <paramref name="coordinates"/> to see a bee there. Ghosts and observers
    /// count: an admin may be watching.
    /// </summary>
    public bool SomeoneWatching(EntityCoordinates coordinates)
    {
        _watchers.Clear();
        _lookup.GetEntitiesInRange(coordinates, WatchRange, _watchers);
        return _watchers.Count > 0;
    }

    /// <summary>
    /// A bee that is already out (an angry bee whose time is up) flies home on a return errand: its task becomes the
    /// errand's, it goes into the hive and the hive gets it back (<see cref="BeeErrandHomeEvent"/>).
    /// </summary>
    public void SendHome(EntityUid bee, EntityUid hive)
    {
        var errand = EnsureComp<BeeErrandComponent>(bee);
        errand.Kind = BeeErrandKind.Return;
        errand.Hive = hive;
        errand.Stage = BeeErrandStage.Back;
        if (!TryComp<HTNComponent>(bee, out var htn))
            return;

        htn.RootTask = new HTNCompoundTask { Task = ErrandTask };
        _npc.WakeNPC(bee, htn);
        _htn.Replan(htn);
    }

    /// <summary>
    /// Whether one more bee may come out around <paramref name="coordinates"/>: bees on errands and angry bees within
    /// <see cref="BeekeepingCVars.AreaBeeRadius"/> are counted, once, and only when a bee is about to leave.
    /// </summary>
    public bool AreaHasRoom(EntityCoordinates coordinates)
    {
        var limit = _cfg.GetCVar(BeekeepingCVars.AreaBeeLimit);
        var radius = _cfg.GetCVar(BeekeepingCVars.AreaBeeRadius);
        if (limit <= 0)
            return false;

        _errandsNear.Clear();
        _lookup.GetEntitiesInRange(coordinates, radius, _errandsNear);
        if (_errandsNear.Count >= limit)
            return false;

        _angryNear.Clear();
        _lookup.GetEntitiesInRange(coordinates, radius, _angryNear);
        var count = _errandsNear.Count;
        foreach (var angry in _angryNear)
        {
            if (!HasComp<BeeErrandComponent>(angry))
                count++;
        }

        return count < limit;
    }
}
