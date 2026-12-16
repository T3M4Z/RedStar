using Content.Server._RedStar.Beekeeping.Components;
using Content.Shared._RedStar.Beekeeping.Data;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._RedStar.Beekeeping.Systems;

/// <summary>
/// A swarm can leave through the air vents: it dives into a vent it can see and comes out of another vent of the same
/// pipe network (a welded vent blocks both ways); the dive through the pipes is the errand's (<see cref="BeeErrandSystem"/>). Only vent pumps, not scrubbers. From the exit it looks for a place
/// to nest, as a swarm does anywhere else.
/// </summary>
public sealed partial class BeeSwarmSystem
{
    [Dependency] private BeeVentSystem _vents = default!;
    private readonly List<EntityUid> _bestExits = [];

    /// <summary>
    /// How far around a place a meat swarm counts the living creatures when it looks for a quiet one, in tiles.
    /// </summary>
    public const float QuietRadius = 8f;

    /// <summary>
    /// A vent in sight of <paramref name="origin"/> on its grid and another vent of the same network on the same map
    /// to come out of, with all the vents of that network it could come out of. Null if there is no such pair. Each
    /// network is gone through once, however many of its vents are in sight.
    /// </summary>
    public (EntityUid Entry, EntityUid Exit, List<EntityUid> Exits)? FindSwarmVentRoute(EntityUid origin,
        EntityUid grid,
        MapCoordinates originMap,
        float range)
    {
        return _vents.SwarmRoute(origin, grid, originMap, range);
    }

    /// <summary>
    /// The exits of the entry's network from which a swarm can find a place to nest: a free locker or crate within
    /// <paramref name="range"/> in clear sight of the vent. A swarm that comes out anywhere else only flies about.
    /// </summary>
    public List<EntityUid> NestExits(EntityUid entry, float range, EntityUid grid,
        IReadOnlyCollection<EntProtoId>? nestParents = null)
    {
        return NestExits(_vents.OtherExits(entry), range, grid, nestParents);
    }

    /// <summary>
    /// Of the given exits, those with a place to nest near them.
    /// </summary>
    public List<EntityUid> NestExits(List<EntityUid> exits, float range, EntityUid grid,
        IReadOnlyCollection<EntProtoId>? nestParents = null, bool requireClosed = false)
    {
        // No swarm changes its reservation during this synchronous search. Only the final
        // destination needs a random choice among the reachable storages.
        CollectReservations(null);
        var nest = new List<EntityUid>();
        foreach (var vent in exits)
        {
            if (FindNest(vent, range, grid, _transform.GetMapCoordinates(vent), 0f, nestParents, requireClosed, true) != null)
                nest.Add(vent);
        }

        return nest;
    }

    /// <summary>
    /// Of the given exits, one with the most living plants around it, by chance among equals. Null if none has any,
    /// which keeps the choice as it was.
    /// </summary>
    public EntityUid? RichestExit(List<EntityUid> exits, float radius)
    {
        return BestExit(exits, radius, plants: true);
    }

    /// <summary>
    /// Prefer exits with fewer living creatures nearby. Break ties uniformly.
    /// </summary>
    public EntityUid? QuietestExit(List<EntityUid> exits, float radius)
    {
        return BestExit(exits, radius, plants: false);
    }

    private EntityUid? BestExit(List<EntityUid> exits, float radius, bool plants)
    {
        _bestExits.Clear();
        // A plant colony needs at least one plant. For a meat colony even a busy
        // exit is eligible when there is no quieter alternative.
        var best = plants ? 1 : int.MinValue;
        foreach (var vent in exits)
        {
            var origin = _transform.GetMapCoordinates(vent);
            var score = plants ? _meat.CountDietPlants(origin, radius) : -_meat.CountLivingNear(origin, radius);
            if (score < best)
                continue;

            if (score > best)
            {
                _bestExits.Clear();
                best = score;
            }

            _bestExits.Add(vent);
        }

        return _bestExits.Count > 0 ? _random.Pick(_bestExits) : null;
    }

    /// <summary>
    /// The quietest other vent of the entry's network, whether or not it has a nest nearby.
    /// </summary>
    public EntityUid? QuietestExit(EntityUid entry, float radius)
    {
        return QuietestExit(_vents.OtherExits(entry), radius);
    }

    /// <summary>
    /// Out of the vent: look for a locker or crate around the exit, or search on.
    /// </summary>
    public void SwarmLeftVent(Entity<BeeSwarmComponent> swarm)
    {
        swarm.Comp.VentExit = null;

        var xform = Transform(swarm);
        if (xform.GridUid is not { } grid)
            return;

        var origin = _transform.GetMapCoordinates(swarm, xform);
        if (PickNestStorage(swarm, swarm.Comp.NestRange, grid, origin, swarm.Comp.Diet == BeehiveDiet.Meat ? QuietRadius : 0f,
                CarriedQueen(swarm)?.NestParents) is { } storage)
        {
            swarm.Comp.Storage = storage;
            SetSearching(swarm, false);
            _errands.SetTarget(swarm.Owner, storage);
            return;
        }

        SetSearching(swarm, true);
        ContinueSearch(swarm);
    }
}
