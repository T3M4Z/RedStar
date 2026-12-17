// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Mind;
using Content.Shared._RedStar.Anomaly;
using Content.Shared._Trauma.Surgery.Graph;
using Content.Shared.Anomaly.Components;
using Content.Shared.Buckle;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Trauma;

// Exercise the same graph, tools, do-afters and patient setup as the other surgery tests.
public sealed partial class SurgeryTest
{
    [Test]
    public async Task AnomalySymbiosisSurgery()
    {
        var (surgeon, patient) = await SetupPatient();
        EntityUid head = default;
        EntityUid core = default;
        var operation = new SurgeryProcedureInstance("ImplantAnomalyCore", null);
        await Server.WaitAssertion(() =>
        {
            // The initial paralysis wears off during closure. Strap the patient down as in theatre.
            var table = SSpawnAtPosition("OperatingTable", TestMap!.GridCoords);
            Assert.That(Server.System<SharedBuckleSystem>().TryBuckle(patient, null, table));
            head = _body.GetOrgan(patient, Head)!.Value;
            var minds = Server.System<MindSystem>();
            minds.TransferTo(minds.CreateMind(null), patient);
            Assert.That(_graph.TryPerformStep(head, surgeon, operation, 0), Is.False);
        });

        await Operate(surgeon, head, "OpenIncision");
        await Operate(surgeon, head, "OpenSkull");
        await Server.WaitAssertion(() =>
        {
            if (_hands.GetActiveItem(surgeon) is { } held)
                Assert.That(_hands.TryDrop(surgeon, held));

            core = SSpawn("AnomalyCoreBluespace");
            Assert.That(_hands.TryPickup(surgeon, core));
            Assert.That(_graph.TryPerformStep(head, surgeon, operation, 0));
        });
        // Losing the required item during the six-second step must leave it usable for a retry.
        await RunSeconds(1);
        await Server.WaitAssertion(() => Assert.That(_hands.TryDrop(surgeon, core)));
        await RunSeconds(6);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<SymbiosisComponent>(patient), Is.False);
            Assert.That(SEntMan.HasComponent<AnomalyComponent>(patient), Is.False);
            Assert.That(SComp<AnomalyCoreComponent>(core).IsDecayed, Is.False);
            Assert.That(_hands.TryPickup(surgeon, core));
            Assert.That(_graph.TryPerformStep(head, surgeon, operation, 0));
        });
        await RunSeconds(7);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.EntityExists(core), Is.False);
            Assert.That(SComp<SymbiosisComponent>(patient).Implanted);
            Assert.That(SComp<AnomalyComponent>(patient).CorePrototype?.Id, Is.EqualTo("AnomalyCoreBluespace"));
        });
        await Operate(surgeon, head, "CloseBones");
        await Server.WaitAssertion(() => Assert.That(SEntMan.HasComponent<SymbiosisComponent>(patient)));
    }
}
