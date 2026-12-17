// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Anomaly;
using Content.Server.Mind;
using Content.Shared.Actions;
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
        static void CheckActions(IEntityManager entities, EntityUid holder, int expected)
        {
            var ids = entities.System<SharedActionsSystem>().GetActions(holder)
                .Select(action => entities.GetComponent<MetaDataComponent>(action.Owner).EntityPrototype?.ID)
                .ToArray();
            Assert.That(ids.Count(id => id == "ActionAnomalyPulse"), Is.EqualTo(expected));
            Assert.That(ids.Count(id => id == "ActionDampenSymbiosis"), Is.EqualTo(expected));
        }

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
            CheckActions(SEntMan, patient, 1);
        });
        await Client.WaitAssertion(() => CheckActions(CEntMan, Client.Session!.AttachedEntity!.Value, 1));

        await Server.WaitAssertion(() => Server.System<ServerAnomalySystem>().EndAnomaly(patient));
        await pair.RunTicksSync(10);
        await Server.WaitAssertion(() => CheckActions(SEntMan, patient, 0));
        await Client.WaitAssertion(() => CheckActions(CEntMan, Client.Session!.AttachedEntity!.Value, 0));
    }
}
