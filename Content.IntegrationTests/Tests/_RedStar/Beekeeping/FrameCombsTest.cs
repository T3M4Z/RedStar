#nullable enable
using System.Linq;
using Content.IntegrationTests.Fixtures;
using Content.Server._RedStar.Beekeeping.Systems;
using Content.Shared._RedStar.Beekeeping.Components;
using Content.Shared.Destructible;
using Content.Shared.Stacks;

namespace Content.IntegrationTests.Tests._RedStar.Beekeeping;

/// <summary>
/// A frame taken apart or broken with combs on it leaves the combs behind.
/// </summary>
[TestOf(typeof(BeeFrameComponent))]
public sealed class FrameCombsTest : GameTest
{
    [Test]
    public async Task HarvestRespectsStackLimitAndConsumesBonusOnce()
    {
        var server = Server;
        var map = await Pair.CreateTestMap();
        var hives = server.System<BeehiveSystem>();

        await server.WaitAssertion(() =>
        {
            var uid = server.EntMan.SpawnEntity("BeeFrameCapped", map.GridCoords);
            var frame = server.EntMan.GetComponent<BeeFrameComponent>(uid);
            frame.Combs = frame.MaxCombs = 30;
            frame.YieldBonus = 15f;
            Assert.That(hives.HarvestCombs((uid, frame)), Is.Zero);
            frame.Uncapped = true;
            Assert.That(hives.HarvestCombs((uid, frame)), Is.EqualTo(45));
            Assert.That(hives.HarvestCombs((uid, frame)), Is.Zero);
            var stacks = server.EntMan.EntityQuery<StackComponent>()
                .Where(stack => stack.StackTypeId == "Honeycomb")
                .Select(stack => stack.Count).ToArray();
            Assert.Multiple(() =>
            {
                Assert.That(stacks, Is.EquivalentTo(new[] { 30, 15 }));
                Assert.That(frame.YieldBonus, Is.Zero);
                Assert.That(frame.Uncapped, Is.False);
                Assert.That(frame.Combs, Is.Zero);
            });

            frame.Combs = 1;
            Assert.That(hives.HarvestCombs((uid, frame)), Is.EqualTo(1));
        });
    }

    [Test]
    public async Task BrokenFrameDropsCombs()
    {
        var server = Server;
        var map = await Pair.CreateTestMap();

        await server.WaitPost(() =>
        {
            var frame = server.EntMan.SpawnEntity("BeeFrameCapped", map.GridCoords);
            Assert.That(server.EntMan.GetComponent<BeeFrameComponent>(frame).Combs, Is.EqualTo(1));
            server.System<SharedDestructibleSystem>().DestroyEntity(frame);
        });
        await RunTicksSync(5);

        await server.WaitAssertion(() =>
        {
            var combs = server.EntMan.EntityQuery<StackComponent>()
                .Where(stack => stack.StackTypeId == "Honeycomb")
                .Sum(stack => stack.Count);
            Assert.That(combs, Is.EqualTo(1));
        });
    }
}
