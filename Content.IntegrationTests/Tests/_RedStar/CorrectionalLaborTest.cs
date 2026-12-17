#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._RedStar.CorrectionalLabor;
using Content.Server.CriminalRecords.Systems;
using Content.Server.Verbs;
using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Security;
using Content.Shared.Station.Components;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Components;
using Content.Shared.StationRecords.Systems;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._RedStar;

[TestFixture]
public sealed class CorrectionalLaborTest : InteractionTest
{
    [Test]
    public async Task SortWithoutCardAndRejectStaleClaims()
    {
        await Server.WaitPost(() =>
        {
            var records = SEntMan.System<StationRecordsSystem>();
            var security = SEntMan.System<CriminalRecordsSystem>();
            var labor = SEntMan.System<CorrectionalLaborSystem>();
            var verbs = SEntMan.System<VerbSystem>();
            var loc = Server.ResolveDependency<ILocalizationManager>();
            var grid = MapData.GridCoords.EntityId;
            var station = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
            // Status changes also rebuild the crew manifest, which reads station job weights.
            SEntMan.EnsureComponent<StationDataComponent>(station);
            SEntMan.EnsureComponent<StationRecordsComponent>(station);
            SEntMan.EnsureComponent<StationMemberComponent>(grid).Station = station;
            var worker = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
            HandSys.AddHand(worker, "hand_left", HandLocation.Left);
            SEntMan.EnsureComponent<DnaComponent>(worker).DNA = "labor-test";
            var key = records.AddRecordEntry<GeneralStationRecord>(station,
                new GeneralStationRecord { Name = "Labor test", DNA = "labor-test", JobPrototype = "Passenger" });
            records.AddRecordEntry(key, new CriminalRecord());
            Assert.That(labor.TryGetDetaineeRecord(worker, worker, out _), Is.False);
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
            Assert.That(labor.TryGetDetaineeRecord(worker, worker, out var actual), Is.True);
            Assert.That(actual, Is.EqualTo(key));

            Action GetAction(string label)
            {
                return verbs.GetLocalVerbs(worker, worker, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString(label)).Act!;
            }

            var ledger = SEntMan.GetComponent<CorrectionalLaborLedgerComponent>(station);
            GetAction("rs-labor-start")();
            var abandoned = ledger.Orders[key.Id];
            var stale = GetAction("rs-labor-file");
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Discharged, null), Is.True);
            Assert.That(ledger.Orders.ContainsKey(key.Id), Is.False);
            Assert.That(abandoned.Pairs, Is.Empty);
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
            GetAction("rs-labor-start")();
            var order = ledger.Orders[key.Id];
            Assert.That(order.Pairs, Has.Count.EqualTo(2));

            void Pick(EntityUid item) =>
                Assert.That(HandSys.TryPickupAnyHand(worker, item, animate: false), Is.True);

            var first = order.Pairs[0];
            var second = order.Pairs[1];
            Pick(first.Request);
            Pick(second.Receipt);
            GetAction("rs-labor-file")();
            Assert.That(order.Pairs, Has.Count.EqualTo(2));
            Assert.That(HandSys.TryDrop(worker, second.Receipt), Is.True);
            Pick(first.Receipt);
            stale();
            Assert.That(order.Pairs, Has.Count.EqualTo(2));
            GetAction("rs-labor-file")();
            Assert.That(order.Pairs, Has.Count.EqualTo(1));
            // Flush the queued deletions before reusing the hands.
            SEntMan.DeleteEntity(first.Request);
            SEntMan.DeleteEntity(first.Receipt);
            Pick(second.Receipt);
            Pick(second.Request);
            GetAction("rs-labor-file")();
            Assert.That(order.Ready, Is.True);
            var claim = GetAction("rs-labor-pay-raisins");
            var duplicate = GetAction("rs-labor-pay-chocolate");
            claim();
            duplicate();
            Assert.That(ledger.Completed, Is.EquivalentTo(new[] { key.Id }));
            Assert.That(ledger.Orders, Is.Empty);
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Discharged, null), Is.True);
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
            Assert.That(ledger.Orders, Is.Empty);
        });
    }
}
