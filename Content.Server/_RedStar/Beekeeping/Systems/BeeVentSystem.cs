using Content.Server.Atmos.Piping.Unary.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.NodeContainer.NodeGroups;
using Content.Shared.Tools.Systems;
using Robust.Shared.Map;

namespace Content.Server._RedStar.Beekeeping.Systems;

/// <summary>
/// Resolves usable pump inlets against the current pipe topology. A hunt needs only one
/// reachable entry per exit, even if a dozen nearby vents lead to the same network.
/// </summary>
public sealed partial class BeeVentSystem : EntitySystem
{
    [Dependency] private NodeContainerSystem _nodes = default!;
    [Dependency] private WeldableSystem _weldable = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private BeeScoutSystem _scout = default!;

    private readonly HashSet<Entity<GasVentPumpComponent>> _near = new();
    private readonly Dictionary<INodeGroup, (EntityUid First, EntityUid? Alternate)> _entries = new();

    public INodeGroup? OpenNetwork(Entity<GasVentPumpComponent> pump)
    {
        if (TerminatingOrDeleted(pump) || _weldable.IsWelded(pump) ||
            !_nodes.TryGetNode<PipeNode>(pump.Owner, pump.Comp.Inlet, out var inlet))
        {
            return null;
        }

        return inlet.NodeGroup;
    }

    public bool Connected(EntityUid? from, EntityUid? to)
    {
        return from is { } entry && to is { } exit && entry != exit &&
               TryComp<GasVentPumpComponent>(entry, out var a) &&
               TryComp<GasVentPumpComponent>(exit, out var b) &&
               Transform(entry).MapID == Transform(exit).MapID &&
               OpenNetwork((entry, a)) is { } network && OpenNetwork((exit, b)) == network;
    }

    public void HuntRoutes(EntityUid hive, MapCoordinates origin, float range, float reach,
        List<(EntityUid Entry, EntityUid Exit, MapCoordinates Position)> routes)
    {
        routes.Clear();
        _near.Clear();
        _lookup.GetEntitiesInRange(origin, range, _near);
        var grid = Transform(hive).GridUid;
        foreach (var vent in _near)
        {
            if (Transform(vent).GridUid != grid || OpenNetwork(vent) is not { } network)
                continue;

            var found = _entries.TryGetValue(network, out var pair);
            if (pair.Alternate != null || !_scout.ClearFlightPath(origin, _transform.GetMapCoordinates(vent), hive, vent))
                continue;

            // When the first entry itself is a possible exit we need a second way in.
            if (found)
                _entries[network] = (pair.First, vent.Owner);
            else
                _entries.Add(network, (vent.Owner, null));
        }

        _near.Clear();
        if (_entries.Count == 0)
            return;

        // Walk pumps once, not every pipe node and not once per candidate entrance.
        var pumps = EntityQueryEnumerator<GasVentPumpComponent, TransformComponent>();
        while (pumps.MoveNext(out var uid, out var pump, out var xform))
        {
            if (xform.MapID != origin.MapId || OpenNetwork((uid, pump)) is not { } network ||
                !_entries.TryGetValue(network, out var pair))
            {
                continue;
            }

            var entry = uid == pair.First ? pair.Alternate : pair.First;
            if (entry == null)
                continue;

            var position = _transform.GetMapCoordinates(uid, xform);
            if ((position.Position - origin.Position).Length() <= reach)
                routes.Add((entry.Value, uid, position));
        }

        _entries.Clear();
    }
}
