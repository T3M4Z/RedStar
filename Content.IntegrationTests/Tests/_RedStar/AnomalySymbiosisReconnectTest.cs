// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Mind;
using Content.Shared._RedStar.Anomaly;
using Content.Shared.Anomaly.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests.Minds;

public sealed partial class MindTests
{
    [Test]
    public async Task AnomalySymbiosisReconnect()
    {
        var pair = await SetupPair();
        var map = await CreateTestMap();
        var mind = GetMind(pair);
        EntityUid patient = default;
        EntityUid? action = null;
        await Server.WaitAssertion(() =>
        {
            patient = SSpawnAtPosition("MobHuman", map.GridCoords);
            Server.System<MindSystem>().TransferTo(mind.Id, patient);
            var device = SSpawn("SymbiosisInducer");
            Assert.That(Server.System<SharedHandsSystem>().TryPickup(patient, device));
            var use = new UseInHandEvent(patient);
            SEntMan.EventBus.RaiseLocalEvent(device, use);
            action = SComp<SymbiosisComponent>(patient).DampenAction;
            Assert.That(action, Is.Not.Null);
        });
        await pair.RunTicksSync(5);
        var session = await DisconnectReconnect(pair);
        await pair.RunTicksSync(5);
        await Server.WaitAssertion(() =>
        {
            Assert.That(session.AttachedEntity, Is.EqualTo(patient));
            Assert.That(SComp<SymbiosisComponent>(patient).DampenAction, Is.EqualTo(action));
            Assert.That(SEntMan.HasComponent<InnerBodyAnomalyComponent>(patient));
        });
    }
}
