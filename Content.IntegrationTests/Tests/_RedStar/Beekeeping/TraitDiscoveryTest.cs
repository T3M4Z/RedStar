#nullable enable
using Content.IntegrationTests.Fixtures;
using Content.Server._RedStar.Beekeeping.Systems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared._RedStar.Beekeeping.Components;
using Content.Shared._RedStar.Beekeeping.Data;
using Content.Shared._RedStar.Beekeeping.Prototypes;
using Content.Shared._RedStar.Beekeeping.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._RedStar.Beekeeping;

/// <summary>
/// A queen's traits stay hidden until the colony shows them or she has worked in a hive a while, the analyzer shows
/// only what is known, and the new traits add up as written.
/// </summary>
[TestOf(typeof(BeeQueenSystem))]
public sealed class TraitDiscoveryTest : GameTest
{
    [Test]
    public async Task RevealAndObserve()
    {
        var server = Server;
        var map = await Pair.CreateTestMap();
        var slots = server.System<ItemSlotsSystem>();
        var queens = server.System<BeeQueenSystem>();
        var analyzer = server.System<ApiaryAnalyzerSystem>();

        await server.WaitAssertion(() =>
        {
            var hive = server.EntMan.SpawnEntity("Beehive", map.GridCoords);
            var hiveComp = server.EntMan.GetComponent<BeehiveComponent>(hive);
            var queen = server.EntMan.SpawnEntity("BeeQueen", map.GridCoords);
            var comp = server.EntMan.GetComponent<BeeQueenComponent>(queen);
            comp.Traits.Clear();
            comp.Traits.AddRange(new ProtoId<BeeTraitPrototype>[] { "Sting", "Productive" });
            comp.Known.Clear();

            var hidden = analyzer.BuildState(queen);
            Assert.Multiple(() =>
            {
                Assert.That(hidden!.Traits, Is.Empty);
                Assert.That(hidden.HiddenTraits, Is.EqualTo(2));
            });

            // Something else happening shows nothing; a sting shows the sting only.
            queens.Reveal((queen, comp), BeeTraitReveal.Egg);
            Assert.That(comp.Known, Is.Empty);
            queens.Reveal((queen, comp), BeeTraitReveal.Sting);
            Assert.That(comp.Known, Is.EquivalentTo(new[] { "Sting" }));

            var half = analyzer.BuildState(queen);
            Assert.Multiple(() =>
            {
                Assert.That(half!.Traits, Is.EquivalentTo(new[] { "Sting" }));
                Assert.That(half.HiddenTraits, Is.EqualTo(1));
            });

            // Working in a hive long enough shows a trait that shows in nothing else.
            Assert.That(slots.TryInsert(hive, hiveComp.QueenSlot, queen, null));
            queens.UpdateObservation((hive, hiveComp), (float) comp.ObserveTime.TotalSeconds / 2f);
            Assert.That(comp.Known, Has.Count.EqualTo(1));
            queens.UpdateObservation((hive, hiveComp), (float) comp.ObserveTime.TotalSeconds / 2f + 1f);
            Assert.That(comp.Known, Is.EquivalentTo(new[] { "Sting", "Productive" }));
        });
    }

    /// <summary>
    /// A daughter knows only what was known of the traits she actually got.
    /// </summary>
    [Test]
    public async Task KnownOfActiveTraits()
    {
        await Server.WaitAssertion(() =>
        {
            var traits = new ProtoId<BeeTraitPrototype>[] { "Sting", "Productive" };
            var known = new ProtoId<BeeTraitPrototype>[] { "Productive", "Lazy" };
            Assert.That(SharedBeehiveSystem.KnownOf(traits, known), Is.EquivalentTo(new[] { "Productive" }));
        });
    }

    [Test]
    public async Task WorkerRevealsOnlyHerOwnQueensTraits()
    {
        var server = Server;
        var map = await Pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var slots = server.System<ItemSlotsSystem>();
            var queens = server.System<BeeQueenSystem>();
            var hive = entities.SpawnAttachedTo("Beehive", map.GridCoords);
            var colony = entities.GetComponent<BeehiveComponent>(hive);
            var first = entities.SpawnAttachedTo("BeeQueen", map.GridCoords);
            var second = entities.SpawnAttachedTo("BeeQueen", map.GridCoords);
            var mother = entities.GetComponent<BeeQueenComponent>(first);
            var replacement = entities.GetComponent<BeeQueenComponent>(second);
            mother.Known.Clear();
            replacement.Known.Clear();
            Assert.That(slots.TryInsert(hive, colony.QueenSlot, first, null), Is.True);
            var bee = entities.SpawnAttachedTo(colony.PollinatorPrototype, map.GridCoords);
            var worker = entities.GetComponent<BeeItemComponent>(bee);
            worker.SourceHive = hive;
            queens.GiveTraits((hive, colony), (bee, worker));

            mother.Traits.Add("EmergencyQueen");
            Assert.That(slots.TryEject(hive, colony.QueenSlot, null, out _), Is.True);
            Assert.That(colony.ColonyTraits.Contains("EmergencyQueen"), Is.True);
            Assert.That(slots.TryInsert(hive, colony.QueenSlot, second, null), Is.True);
            Assert.That(colony.ColonyTraits, Is.Empty);

            queens.Reveal((bee, worker), BeeTraitReveal.Pollination);
            Assert.That(mother.Known.Contains("PestControl"), Is.True);
            Assert.That(replacement.Known, Is.Empty);
            Assert.That(worker.Traits.Contains("EmergencyQueen"), Is.False);
        });
    }

    [Test]
    public async Task DaughterInheritsOnlyActiveKnownTraitsWithinHerSlots()
    {
        var map = await Pair.CreateTestMap();
        await Server.WaitAssertion(() =>
        {
            var entities = Server.EntMan;
            var slots = Server.System<ItemSlotsSystem>();
            var hive = entities.SpawnAttachedTo("Beehive", map.GridCoords);
            var comp = entities.GetComponent<BeehiveComponent>(hive);
            var queen = entities.SpawnAttachedTo("BeeQueen", map.GridCoords);
            var mother = entities.GetComponent<BeeQueenComponent>(queen);
            mother.Traits.Add("Productive");
            mother.Traits.Add("Lazy");
            mother.Known.Add("Lazy");
            mother.Slots = 2;
            mother.Instability = 5;
            Assert.That(slots.TryInsert(hive, comp.FrameSlots[0], entities.SpawnAttachedTo("BeeFrame", map.GridCoords), null));
            Assert.That(slots.TryInsert(hive, comp.QueenSlot, queen, null));
            comp.Bees = comp.SwarmMinBees;
            Assert.That(Server.System<BeeSwarmSystem>().TrySwarm((hive, comp)), Is.True);

            var daughter = slots.GetItemOrNull(hive, comp.QueenSlot);
            Assert.That(daughter, Is.Not.Null.And.Not.EqualTo(queen));
            var child = entities.GetComponent<BeeQueenComponent>(daughter!.Value);
            Assert.That(child.Traits, Is.EquivalentTo(new ProtoId<BeeTraitPrototype>[] { "PestControl", "Productive" }));
            Assert.That(child.Known, Is.EquivalentTo(new ProtoId<BeeTraitPrototype>[] { "PestControl" }));
            Assert.That(child.Instability, Is.Zero);
            Assert.That(mother.Instability, Is.EqualTo(5));
        });
    }

    [Test]
    public async Task NewTraitTotals()
    {
        var hive = Server.System<BeehiveSystem>();
        await Server.WaitAssertion(() =>
        {
            BeeTraitTotals Of(string id) => hive.GetTotals(new ProtoId<BeeTraitPrototype>[] { id });

            Assert.Multiple(() =>
            {
                Assert.That(Of("Bountiful").FlightPollination, Is.GreaterThan(0f));
                Assert.That(Of("FrostHardy").ColdTolerance, Is.EqualTo(30f));
                Assert.That(Of("HeatHardy").HeatTolerance, Is.EqualTo(30f));
                Assert.That(Of("Calm").AngryPerHit, Is.EqualTo(-1));
                Assert.That(Of("Calm").AngryDamageStep, Is.EqualTo(2f));
                Assert.That(Of("Waxy").CapWax, Is.EqualTo(2));
                Assert.That(Of("Honeyed").CombYield, Is.EqualTo(1.5f));
                Assert.That(Of("Restless").EggWait, Is.EqualTo(0.5f));
                Assert.That(Of("ShortLived").Lifetime, Is.EqualTo(0.5f));
                Assert.That(Of("Skittish").ColdTolerance, Is.LessThan(0f));
                Assert.That(Of("Skittish").PressureTolerance, Is.LessThan(0f));
            });
        });
    }
}
