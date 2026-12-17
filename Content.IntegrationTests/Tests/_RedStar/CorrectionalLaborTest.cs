#nullable enable
using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._RedStar.CorrectionalLabor;
using Content.Server.CriminalRecords.Systems;
using Content.Server.Verbs;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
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
    [TestCase("shop")]
    [TestCase("dice")]
    [TestCase("contract")]
    public async Task SortWithoutCardAndRejectStaleClaims(string route)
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

            Action GetAction(string label, EntityUid? actor = null)
            {
                return verbs.GetLocalVerbs(worker, actor ?? worker, typeof(InteractionVerb))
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
            var account = order.Account;
            Assert.That(account.Filed, Is.True);
            Assert.That(account.Balance, Is.EqualTo(2));
            Assert.That(account.Trust, Is.EqualTo(1));
            SEntMan.DeleteEntity(second.Request);
            SEntMan.DeleteEntity(second.Receipt);

            var stalePurchase = GetAction("rs-labor-raisins");
            if (route == "dice")
            {
                GetAction("rs-labor-die")();
                Assert.That(account.Balance, Is.Zero);
                var die = SEntMan.SpawnAttachedTo("d6Dice", MapData.GridCoords);
                Pick(die);
                var swap = GetAction("rs-labor-cheat");
                swap();
                swap();
                Assert.That(account.Trust, Is.Zero);
                Assert.That(SEntMan.IsQueuedForDeletion(die), Is.True);
                Assert.That(account.Cheated, Is.True);
                return;
            }

            GetAction("rs-labor-chips")();
            stalePurchase();
            Assert.That(account.Balance, Is.EqualTo(1));
            GetAction("rs-labor-chocolate")();
            Assert.That(account.Balance, Is.Zero);
            var bag = SEntMan.SpawnAttachedTo("FoodPacketChipsTrash", MapData.GridCoords);
            var wrapper = SEntMan.SpawnAttachedTo("FoodPacketChocolateTrash", MapData.GridCoords);
            Pick(bag);
            GetAction("rs-labor-recycle")();
            Assert.That(account.Recycled, Is.False);
            Assert.That(HandSys.IsHolding(worker, bag), Is.True);
            Pick(wrapper);

            if (route == "contract")
            {
                var access = SEntMan.System<SharedAccessSystem>();
                var sponsor = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                var guard = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                SEntMan.EnsureComponent<AccessComponent>(sponsor);
                SEntMan.EnsureComponent<AccessComponent>(guard);
                Assert.That(access.TrySetTags(sponsor, ["Janitor"]), Is.True);
                Assert.That(access.TrySetTags(guard, ["Brig"]), Is.True);
                GetAction("rs-labor-contract", sponsor)();
                var accept = GetAction("rs-labor-accept");
                GetAction("rs-labor-cancel")();
                accept();
                Assert.That(order.Accepted, Is.False);
                GetAction("rs-labor-contract", sponsor)();
                GetAction("rs-labor-accept")();
                GetAction("rs-labor-escort", guard)();
                var deliver = GetAction("rs-labor-deliver");
                Assert.That(access.TrySetTags(guard, []), Is.True);
                deliver();
                Assert.That(account.Recycled, Is.False);
                Assert.That(access.TrySetTags(guard, ["Brig"]), Is.True);
                GetAction("rs-labor-deliver")();
                Assert.That(order.ContractCompleted, Is.True);
                GetAction("rs-labor-request")();
                Assert.That(order.ReviewRequested, Is.True);
                GetAction("rs-labor-inspect", guard)();
                Assert.That(labor.TryGetDetaineeRecord(worker, worker, out _), Is.True);
            }
            else
            {
                var recycle = GetAction("rs-labor-recycle");
                recycle();
                recycle();
                Assert.That(order.ContractCompleted, Is.False);
            }

            Assert.That(account.Balance, Is.EqualTo(1));
            Assert.That(account.Trust, Is.EqualTo(2));
            Assert.That(SEntMan.IsQueuedForDeletion(bag), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(wrapper), Is.True);
            var beforeRelease = GetAction("rs-labor-raisins");
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Discharged, null), Is.True);
            Assert.That(ledger.Orders, Is.Empty);
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
            beforeRelease();
            Assert.That(ledger.Orders[key.Id].Account, Is.SameAs(account));
            Assert.That(account.Balance, Is.EqualTo(1));
            Assert.That(ledger.Orders[key.Id].ReviewRequested, Is.False);
            Assert.That(ledger.Orders[key.Id].ContractCompleted, Is.False);
            GetAction("rs-labor-raisins")();
            Assert.That(account.Balance, Is.Zero);
        });
    }
}
