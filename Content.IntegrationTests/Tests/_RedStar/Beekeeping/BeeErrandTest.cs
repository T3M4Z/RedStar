#nullable enable
using System.Collections.Generic;
using Content.IntegrationTests.Fixtures;
using Content.Server._RedStar.Beekeeping.Components;
using Content.Server._RedStar.Beekeeping.Systems;
using Content.Server.Atmos.EntitySystems;
using Content.Shared._RedStar.Beekeeping.Components;
using Content.Shared._RedStar.Beekeeping.Data;
using Content.Shared.Atmos;
using Content.Shared.Botany.Systems;
using Content.Shared.CCVar;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._RedStar.Beekeeping;

/// <summary>
/// A visible forager is an NPC on an errand: it flies to the tray by itself, visits it and comes home, and the colony
/// keeps its bee. A forager that is killed on the way is a bee the colony loses. Caught by hand it is the same bee,
/// counted outside its hive, and let go it flies back in.
/// </summary>
[TestOf(typeof(BeeErrandSystem))]
public sealed class BeeErrandTest : GameTest
{
    private EntityUid _hive;
    private EntityUid _tray;
    private bool? _previousPathfinding;

    [TearDown]
    public async Task RestorePathfinding()
    {
        if (_previousPathfinding is not { } previous)
            return;

        _previousPathfinding = null;
        var server = Server;
        await server.WaitPost(() => server.ResolveDependency<IConfigurationManager>().SetCVar(CCVars.PathfindingEnabled, previous));
    }

    private async Task Build(TestMapData map)
    {
        var server = Server;
        await server.WaitPost(() =>
        {
            var config = server.ResolveDependency<IConfigurationManager>();
            _previousPathfinding = config.GetCVar(CCVars.PathfindingEnabled);
            config.SetCVar(CCVars.PathfindingEnabled, true);

            // Breathable air: bees do not fly into vacuum.
            var air = new GasMixture(Atmospherics.CellVolume)
            {
                Temperature = Atmospherics.T20C,
            };
            air.AdjustMoles(Gas.Oxygen, Atmospherics.OxygenMolesStandard);
            air.AdjustMoles(Gas.Nitrogen, Atmospherics.NitrogenMolesStandard);
            server.System<AtmosphereSystem>().SetMapAtmosphere(map.MapUid, false, air);

            var mapSystem = server.System<SharedMapSystem>();
            for (var x = 0; x <= 5; x++)
            {
                for (var y = -1; y <= 1; y++)
                {
                    mapSystem.SetTile(map.Grid.Owner, map.Grid.Comp, new Vector2i(x, y), map.Tile.Tile);
                }
            }

            _hive = server.EntMan.SpawnEntity("Beehive", new EntityCoordinates(map.Grid, 0.5f, 0.5f));
            _tray = server.EntMan.SpawnEntity("HydroponicsTrayEmpty", new EntityCoordinates(map.Grid, 5.5f, 0.5f));
            server.EntMan.GetComponent<BeehiveComponent>(_hive).Bees = 5;
        });
        await RunTicksSync(10);
    }

    [Test]
    public async Task ScoutPrefersTheNearestUnknownLivingTray()
    {
        var map = await Pair.CreateTestMap();
        await Build(map);
        await Server.WaitAssertion(() =>
        {
            var entities = Server.EntMan;
            var near = entities.SpawnEntity("HydroponicsTrayEmpty", new EntityCoordinates(map.Grid, 2.5f, 1.5f));
            var trays = Server.System<PlantTraySystem>();
            foreach (var tray in new[] { near, _tray })
            {
                var coords = entities.GetComponent<TransformComponent>(tray).Coordinates;
                trays.PlantingPlantInTray(tray, entities.SpawnEntity("WheatPlants", coords));
            }

            var scout = Server.System<BeeScoutSystem>();
            var hive = new Entity<BeehiveComponent>(_hive, entities.GetComponent<BeehiveComponent>(_hive));
            var found = new List<EntityUid>();
            scout.FindNewTrays(hive, 1, found);
            Assert.That(found, Is.EqualTo(new[] { near }));
            scout.AddSource(hive, near, Server.Timing.CurTime);
            scout.FindNewTrays(hive, 1, found);
            Assert.That(found, Is.EqualTo(new[] { _tray }));
            scout.FindNewTrays(hive, 0, found);
            Assert.That(found, Is.Empty);
        });
    }

    [Test]
    public async Task ForagerFliesThereAndHome()
    {
        var map = await Pair.CreateTestMap();
        await Build(map);
        var server = Server;
        EntityUid bee = default;

        await server.WaitPost(() =>
        {
            var hive = new Entity<BeehiveComponent>(_hive, server.EntMan.GetComponent<BeehiveComponent>(_hive));
            bee = server.System<BeeErrandSystem>().TrySpawnForager(hive, server.EntMan.GetComponent<TransformComponent>(_hive), _tray)
                  ?? EntityUid.Invalid;
            Assert.That(bee.IsValid(), "the forager flew out");
        });

        // It gets near the tray by itself.
        var reached = false;
        for (var i = 0; i < 60 && !reached; i++)
        {
            await RunTicksSync(15);
            await server.WaitPost(() =>
            {
                if (server.EntMan.Deleted(bee))
                    return;

                var xforms = server.System<SharedTransformSystem>();
                reached = (xforms.GetWorldPosition(bee) - xforms.GetWorldPosition(_tray)).Length() < 1.5f;
            });
        }

        Assert.That(reached, "the forager reached the tray");

        await RunSeconds(20);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.Deleted(bee), "the forager came home");
            Assert.That(server.EntMan.GetComponent<BeehiveComponent>(_hive).Bees, Is.EqualTo(5), "the colony kept its bee");
        });
    }

    [Test]
    public async Task KilledForagerIsLost()
    {
        var map = await Pair.CreateTestMap();
        await Build(map);
        var server = Server;

        await server.WaitAssertion(() =>
        {
            var hive = new Entity<BeehiveComponent>(_hive, server.EntMan.GetComponent<BeehiveComponent>(_hive));
            var bee = server.System<BeeErrandSystem>().TrySpawnForager(hive, server.EntMan.GetComponent<TransformComponent>(_hive), _tray);
            Assert.That(bee, Is.Not.Null);
            server.EntMan.DeleteEntity(bee!.Value);
            Assert.That(hive.Comp.Bees, Is.EqualTo(4), "the colony lost the bee");
        });
    }

    [Test]
    public async Task CatchingCannotBypassTheOutsideLimit()
    {
        await Build(await Pair.CreateTestMap());
        await Server.WaitAssertion(() =>
        {
            var entities = Server.EntMan;
            var hive = entities.GetComponent<BeehiveComponent>(_hive);
            var position = entities.GetComponent<TransformComponent>(_hive);
            hive.MaxOutBees = 1;
            var errands = Server.System<BeeErrandSystem>();
            var first = errands.TrySpawnForager((_hive, hive), position, _tray);
            var second = errands.TrySpawnForager((_hive, hive), position, _tray);
            Assert.That(first, Is.Not.Null);
            Assert.That(second, Is.Not.Null);
            var hands = Server.System<SharedHandsSystem>();
            var user = entities.SpawnAttachedTo("MobHuman", position.Coordinates);
            Assert.That(hands.TryPickupAnyHand(user, first!.Value), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, second!.Value), Is.False);
            Assert.That(hive.OutBees, Is.EqualTo(1));
            Assert.That(hive.Bees, Is.EqualTo(4));

            var item = entities.GetComponent<BeeItemComponent>(first.Value);
            var hives = Server.System<BeehiveSystem>();
            Assert.That(hives.TryReturnBee((_hive, hive), (first.Value, item), null), Is.True);
            Assert.That(hives.TryReturnBee((_hive, hive), (first.Value, item), null), Is.False);
            Assert.That(hive.OutBees, Is.Zero);
            Assert.That(hive.Bees, Is.EqualTo(5));
        });
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyLosingTheScoutCostsABee(bool recall)
    {
        await Build(await Pair.CreateTestMap());
        await Server.WaitAssertion(() =>
        {
            var entities = Server.EntMan;
            var hive = entities.GetComponent<BeehiveComponent>(_hive);
            var position = entities.GetComponent<TransformComponent>(_hive);
            Assert.That(Server.System<BeeErrandSystem>().TrySpawnScout((_hive, hive), position, [_tray]), Is.True);
            var flyer = hive.ScoutFlyer!.Value;
            if (recall)
                Server.System<BeeScoutSystem>().RecallScout(hive);
            else
                entities.DeleteEntity(flyer);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var hive = Server.EntMan.GetComponent<BeehiveComponent>(_hive);
            Assert.That(hive.ScoutFlyer, Is.Null);
            Assert.That(hive.Bees, Is.EqualTo(recall ? 5 : 4));
            Assert.That(hive.ScoutState, Is.EqualTo(recall ? BeeScoutState.Home : BeeScoutState.Lost));
        });
    }

    [Test]
    public async Task WithdrawingLastWorkerCancelsItsFlightWithoutLosingScout()
    {
        await Build(await Pair.CreateTestMap());
        await Server.WaitAssertion(() =>
        {
            var entities = Server.EntMan;
            var hive = entities.GetComponent<BeehiveComponent>(_hive);
            var position = entities.GetComponent<TransformComponent>(_hive);
            var errands = Server.System<BeeErrandSystem>();
            hive.Bees = 2;
            Assert.That(errands.TrySpawnForager((_hive, hive), position, _tray), Is.Not.Null);
            Assert.That(errands.TrySpawnForager((_hive, hive), position, _tray), Is.Null);
            Assert.That(Server.System<BeehiveSystem>().RemoveHomeBee((_hive, hive)), Is.True);
            Assert.That(hive.Foragers, Is.Empty);
        });
        await RunTicksSync(3);
        await Server.WaitAssertion(() =>
        {
            var comp = Server.EntMan.GetComponent<BeehiveComponent>(_hive);
            Assert.That(comp.Bees, Is.EqualTo(1));
            Assert.That(comp.ScoutState, Is.EqualTo(BeeScoutState.Home));
        });
    }

    [Test]
    public async Task CaughtForagerStaysTheSameBee()
    {
        var map = await Pair.CreateTestMap();
        await Build(map);
        var server = Server;
        var hands = server.System<SharedHandsSystem>();
        EntityUid bee = default;
        EntityUid user = default;

        await server.WaitAssertion(() =>
        {
            var hive = new Entity<BeehiveComponent>(_hive, server.EntMan.GetComponent<BeehiveComponent>(_hive));
            bee = server.System<BeeErrandSystem>().TrySpawnForager(hive, server.EntMan.GetComponent<TransformComponent>(_hive), _tray)
                  ?? EntityUid.Invalid;
            Assert.That(bee.IsValid(), "the forager flew out");
            Assert.That(server.EntMan.GetComponent<BeeItemComponent>(bee).SourceHive, Is.EqualTo(_hive),
                "a bee in the air already knows its hive, so the analyzer can read it");

            user = server.EntMan.SpawnEntity("MobHuman", new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            Assert.That(hands.TryPickupAnyHand(user, bee, checkActionBlocker: false), "the forager was caught");

            var item = server.EntMan.GetComponent<BeeItemComponent>(bee);
            Assert.Multiple(() =>
            {
                Assert.That(server.EntMan.HasComponent<BeeErrandComponent>(bee), Is.False,
                    "the caught bee left its errand");
                Assert.That(item.CountedOutside, "it is counted outside its hive");
                Assert.That(item.SourceHive, Is.EqualTo(_hive));
                Assert.That(hive.Comp.Bees, Is.EqualTo(4));
                Assert.That(hive.Comp.OutBees, Is.EqualTo(1));
            });

            Assert.That(hands.TryDrop(user, bee, checkActionBlocker: false), "the bee was let go");
        });

        await RunSeconds(20);
        await server.WaitAssertion(() =>
        {
            var hive = server.EntMan.GetComponent<BeehiveComponent>(_hive);
            Assert.Multiple(() =>
            {
                Assert.That(server.EntMan.Deleted(bee), "the bee flew back into its hive");
                Assert.That(hive.Bees, Is.EqualTo(5));
                Assert.That(hive.OutBees, Is.Zero);
            });
        });
    }
}
