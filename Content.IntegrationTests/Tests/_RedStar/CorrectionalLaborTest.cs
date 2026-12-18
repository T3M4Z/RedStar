using Content.Shared.Stacks;
#nullable enable
using System.Linq;
using Content.Shared._RedStar.CorrectionalLabor;
using Robust.Server.GameObjects;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._RedStar.CorrectionalLabor;
using Content.Server.CriminalRecords.Systems;
using Content.Server.Verbs;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Chemistry.EntitySystems;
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
using Robust.Shared.Map;
using Robust.Shared.Map.Components;

namespace Content.IntegrationTests.Tests._RedStar;

[TestFixture]
public sealed class CorrectionalLaborTest : InteractionTest
{
    [TestCase("legacy")]
    [TestCase("single")]
    [TestCase("common")]
    [TestCase("full")]
    public async Task PrisonTestSetupAndReset(string mode)
    {
        await Server.WaitPost(() =>
        {
            var grid = MapData.GridCoords.EntityId;
            var mapGrid = SEntMan.GetComponent<MapGridComponent>(grid);
            var map = SEntMan.System<SharedMapSystem>();
            var floor = map.GetTileRef(grid, mapGrid, MapData.GridCoords).Tile;
            var origin = map.AlignToGrid(MapData.GridCoords);
            for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
                map.SetTile(grid, mapGrid, origin.Offset(new System.Numerics.Vector2(x, y)), floor);

            var station = SEntMan.SpawnAttachedTo(null, origin);
            SEntMan.EnsureComponent<StationDataComponent>(station);
            SEntMan.EnsureComponent<StationRecordsComponent>(station);
            SEntMan.EnsureComponent<StationMemberComponent>(grid).Station = station;
            var admin = SEntMan.SpawnAttachedTo("InteractionTestMob", origin);
            var labor = SEntMan.System<CorrectionalLaborSystem>();
            var loc = Server.ResolveDependency<ILocalizationManager>();
            Assert.That(labor.RunLab(default, admin, ["status"], out var missing), Is.False);
            Assert.That(missing, Is.Null);
            string[] setup = mode == "legacy" ? ["setup"] : ["setup", mode];
            Assert.That(labor.RunLab(default, admin, setup), Is.True);
            Assert.That(labor.RunLab(default, admin, ["setup"]), Is.False);
            var ledger = SEntMan.GetComponent<CorrectionalLaborLedgerComponent>(station);
            var two = mode is "common" or "full";
            Assert.That(ledger.Orders.Count, Is.EqualTo(two ? 2 : 1));
            Assert.That(labor.RunLab(default, admin, ["select", "3"]), Is.False);
            Assert.That(labor.RunLab(default, admin, ["select", "2"]), Is.EqualTo(two));
            if (two)
            {
                Assert.That(labor.RunLab(default, admin, ["balance", "2"]), Is.True);
                Assert.That(labor.RunLab(default, admin, ["select", "1"]), Is.True);
            }

            var first = ledger.Orders.Values.Single(o => o.Account.Balance == 0);
            Assert.That(labor.RunLab(default, admin, ["balance", "4"]), Is.False);
            Assert.That(labor.RunLab(default, admin, ["balance", "3"]), Is.True);
            string Output(int selected, int batches, int escorted) => loc.GetString("rs-labor-lab-output",
                ("selected", selected), ("total", two ? 2 : 1), ("batches", batches), ("escorted", escorted));
            first.Account.Pressed = 2;
            first.Account.EscortDelivered = true;
            var revision = first.Revision;
            var summary = loc.GetString("rs-labor-summary", ("balance", 3), ("trust", 0));
            Assert.That(labor.RunLab(default, admin, ["status"], out var active), Is.True);
            Assert.That(active, Does.Contain(summary));
            Assert.That(active, Does.Contain(Output(1, 2, 1)));
            Assert.That(active, Does.Contain(loc.GetString("rs-labor-free")));
            Assert.That(first.Revision, Is.EqualTo(revision));
            Assert.That(first.Account.Balance, Is.EqualTo(3));
            Assert.That(labor.RunLab(default, admin, ["release"]), Is.True);
            Assert.That(labor.RunLab(default, admin, ["status"], out var inactive), Is.True);
            Assert.That(inactive, Does.Contain(Output(1, 2, 1)));
            Assert.That(inactive, Does.EndWith(summary + "\n" + loc.GetString("rs-labor-lab-inactive")));
            Assert.That(ledger.Orders.Count, Is.EqualTo(two ? 1 : 0));
            Assert.That(labor.RunLab(default, admin, ["detain"]), Is.True);
            Assert.That(ledger.Orders.Values.Single(o => o.Dna == first.Dna).Account, Is.SameAs(first.Account));
            Assert.That(labor.RunLab(default, admin, ["reset"]), Is.True);
            Assert.That(ledger.Orders.Values.Single(o => o.Dna == first.Dna).Account.Balance, Is.Zero);
            Assert.That(labor.RunLab(default, admin, ["status"], out var reset), Is.True);
            Assert.That(reset, Does.Contain(Output(1, 0, 0)));
            if (two)
            {
                Assert.That(labor.RunLab(default, admin, ["select", "2"]), Is.True);
                Assert.That(labor.RunLab(default, admin, ["status"], out var other), Is.True);
                Assert.That(other, Does.Contain(Output(2, 0, 0)));
                Assert.That(other, Does.Contain(loc.GetString("rs-labor-summary", ("balance", 2), ("trust", 0))));
            }

            Assert.That(reset, Does.Contain(loc.GetString("rs-labor-summary", ("balance", 0), ("trust", 0))));
            var stranger = new Robust.Shared.Network.NetUserId(new Guid("00000000-0000-0000-0000-000000000021"));
            Assert.That(labor.RunLab(stranger, admin, ["cleanup"]), Is.False);
            Assert.That(labor.RunLab(stranger, admin, ["balance", "2"]), Is.False);
            var outsider = SEntMan.SpawnAttachedTo("Pen", origin);
            var labs = SEntMan.EntityQueryEnumerator<PrisonTestComponent>();
            Assert.That(labs.MoveNext(out _, out var lab), Is.True);
            var testBody = lab!.Inmates[0].Body;
            Assert.That(labor.RunLab(default, testBody, ["cleanup"]), Is.False);
            Assert.That(HandSys.TryPickupAnyHand(testBody, outsider, animate: false), Is.True);
            Assert.That(labor.RunLab(default, admin, ["cleanup"]), Is.False);
            Assert.That(HandSys.IsHolding(testBody, outsider), Is.True);
            Assert.That(HandSys.TryDrop(testBody, outsider), Is.True);
            var pending = ledger.Orders.Values.Single(o => o.Dna == first.Dna);
            var paper = SEntMan.SpawnAttachedTo("RS14RequestKitchen", origin);
            var receipt = SEntMan.SpawnAttachedTo("RS14ReceiptFlour", origin);
            pending.Pairs.Add((paper, receipt));
            var foreign = SEntMan.SpawnAttachedTo("Pen", new EntityCoordinates(paper, System.Numerics.Vector2.Zero));
            Assert.That(labor.RunLab(default, admin, ["select", "1"]), Is.True);
            foreach (var command in new[] { "release", "reset", "cleanup" })
            {
                Assert.That(labor.RunLab(default, admin, [command]), Is.False, command);
                Assert.That(pending.Pairs, Has.Count.EqualTo(1));
                Assert.That(SEntMan.IsQueuedForDeletion(paper), Is.False);
                Assert.That(SEntMan.IsQueuedForDeletion(foreign), Is.False);
                Assert.That(ledger.Orders.Count, Is.EqualTo(two ? 2 : 1));
            }

            SEntMan.DeleteEntity(foreign);
            var testItem = SEntMan.SpawnAttachedTo("Pen", origin);
            ledger.Accounts[first.Dna].LabItems!.Add(testItem);
            Assert.That(labor.RunLab(default, admin, ["select", "1"]), Is.True);
            Assert.That(labor.RunLab(default, admin, ["reset"]), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(paper), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(receipt), Is.True);
            Assert.That(SEntMan.IsQueuedForDeletion(testItem), Is.True);
            Assert.That(labor.RunLab(default, admin, ["cleanup"]), Is.True);
            Assert.That(ledger.Orders, Is.Empty);
            Assert.That(ledger.Accounts, Is.Empty);
            Assert.That(SEntMan.IsQueuedForDeletion(outsider), Is.False);
            Assert.That(SEntMan.IsQueuedForDeletion(admin), Is.False);
            Assert.That(labor.RunLab(default, admin, ["cleanup"]), Is.False);
        });
    }

    [Test]
    public async Task AmbiguousRecordAndChangedIdentityCannotClaim()
    {
        await Server.WaitPost(() =>
        {
            var records = SEntMan.System<StationRecordsSystem>();
            var security = SEntMan.System<CriminalRecordsSystem>();
            var labor = SEntMan.System<CorrectionalLaborSystem>();
            var grid = MapData.GridCoords.EntityId;
            var member = SEntMan.EnsureComponent<StationMemberComponent>(grid);
            var station = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
            SEntMan.EnsureComponent<StationDataComponent>(station);
            SEntMan.EnsureComponent<StationRecordsComponent>(station);
            member.Station = station;
            var actor = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
            var dna = SEntMan.EnsureComponent<DnaComponent>(actor);
            dna.DNA = "prison-same";
            StationRecordKey Register() => records.AddRecordEntry<GeneralStationRecord>(station,
                new GeneralStationRecord { Name = "Test", DNA = dna.DNA, JobPrototype = "Passenger" });
            var key = Register();
            records.AddRecordEntry(key, new CriminalRecord());
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
            var ledger = SEntMan.GetComponent<CorrectionalLaborLedgerComponent>(station);
            var account = ledger.Orders[key.Id].Account;
            account.Balance = 1;
            var duplicate = Register();
            Assert.That(labor.TryGetDetaineeRecord(actor, actor, out _), Is.False);
            Assert.That(records.RemoveRecord(duplicate), Is.True);
            Assert.That(labor.TryGetDetaineeRecord(actor, actor, out _), Is.True);
            dna.DNA = "changed";
            Assert.That(labor.TryGetDetaineeRecord(actor, actor, out _), Is.False);
            dna.DNA = "prison-same";
            var replacement = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
            SEntMan.EnsureComponent<DnaComponent>(replacement).DNA = dna.DNA;
            Assert.That(labor.TryGetDetaineeRecord(replacement, replacement, out var same), Is.True);
            Assert.That(same, Is.EqualTo(key));
            Assert.That(ledger.Accounts.Count, Is.EqualTo(1));
            var other = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
            SEntMan.EnsureComponent<StationDataComponent>(other);
            SEntMan.EnsureComponent<StationRecordsComponent>(other);
            member.Station = other;
            Assert.That(labor.TryGetDetaineeRecord(actor, actor, out _), Is.False);
            member.Station = station;
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Discharged, null), Is.True);
            Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
            Assert.That(ledger.Orders[key.Id].Account, Is.SameAs(account));
            Assert.That(account.Balance, Is.EqualTo(1));
        });
    }

    [TestCase("replacement")]
    [TestCase("ramen")]
    [TestCase("shop")]
    [TestCase("press")]
    [TestCase("dice")]
    [TestCase("transfer")]
    [TestCase("transfer-paid")]
    [TestCase("live-dna")]
    [TestCase("station-return")]
    [TestCase("contract")]
    [TestCase("after-cleanup")]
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

            var ui = SEntMan.System<UserInterfaceSystem>();
            EntityUid Place(string prototype) => SEntMan.SpawnAtPosition(prototype, MapData.GridCoords);
            var desk = Place("RS14PrisonDesk");
            var terminal = Place("RS14PrisonTerminal");
            var shop = Place("RS14PrisonShop");
            var staff = Place("RS14PrisonStaff");
            var recycler = Place(route == "press" ? "RS14PrisonWorkshop" : "RS14CorrectionalLaborStation");
            var heater = Place("RS14PrisonHeater");

            PrisonPage Open(EntityUid device, EntityUid actor)
            {
                ui.OpenUi(device, PrisonUiKey.Main, actor);
                return labor.HandleRequest(device, actor, new PrisonRequest());
            }

            Action GetAction(string label, EntityUid? actor = null)
            {
                var user = actor ?? worker;
                var device = label switch
                {
                    "rs-labor-start" or "rs-labor-reissue" or "rs-labor-file" => desk,
                    "rs-labor-heat" => heater,
                    "rs-labor-contract" or "rs-labor-escort" or "rs-labor-confirm" => staff,
                    "rs-labor-press" or "rs-labor-recycle" or "rs-labor-deliver" or "rs-labor-deliver-unpaid" => recycler,
                    "rs-labor-request" or "rs-labor-accept" or "rs-labor-cancel" => terminal,
                    _ => shop,
                };
                var page = Open(device, user);
                var index = page.Rows.FindIndex(row => row.Enabled && row.Text.Contains(loc.GetString(label)));
                Assert.That(index, Is.GreaterThanOrEqualTo(0), label + " " + page.Details);
                var request = new PrisonRequest(page.Ticket, index);
                return () => labor.HandleRequest(device, user, request);
            }

            Assert.That(Open(staff, worker).Rows, Is.Empty);
            Assert.That(Open(shop, worker).Rows.All(r => !r.Enabled), Is.True);
            Assert.That(verbs.GetLocalVerbs(worker, worker, typeof(InteractionVerb))
                .Any(v => v.Text == loc.GetString("rs-labor-start")), Is.False);

            var ledger = SEntMan.GetComponent<CorrectionalLaborLedgerComponent>(station);
            var early = Open(desk, worker);
            labor.HandleRequest(desk, worker, new PrisonRequest(early.Ticket, int.MaxValue));
            Assert.That(ledger.Orders[key.Id].Pairs, Is.Empty);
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

            if (route == "replacement")
            {
                var replacement = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                SEntMan.EnsureComponent<DnaComponent>(replacement).DNA = order.Dna;
                var denied = Open(desk, replacement);
                Assert.That(denied.Rows, Is.Empty);
                var originals = order.Pairs.ToArray();
                var revision = order.Revision;
                SEntMan.DeleteEntity(worker);
                labor.HandleRequest(desk, replacement, new PrisonRequest(denied.Ticket, 0));
                Assert.That(order.Revision, Is.EqualTo(revision));
                GetAction("rs-labor-reissue", replacement)();
                Assert.That(order.Revision, Is.EqualTo(revision));
                order.ReissueAt = TimeSpan.Zero;
                var reissue = GetAction("rs-labor-reissue", replacement);
                reissue();
                reissue();
                Assert.That(order.Worker, Is.EqualTo(replacement));
                Assert.That(order.Revision, Is.EqualTo(revision + 1));
                Assert.That(order.Pairs, Has.Count.EqualTo(2));
                foreach (var (request, receipt) in originals)
                {
                    Assert.That(SEntMan.IsQueuedForDeletion(request), Is.True);
                    Assert.That(SEntMan.IsQueuedForDeletion(receipt), Is.True);
                }

                Assert.That(order.Account.Balance, Is.Zero);
                Assert.That(ledger.Accounts.Count, Is.EqualTo(1));
                return;
            }

            void Pick(EntityUid item) =>
                Assert.That(HandSys.TryPickupAnyHand(worker, item, animate: false), Is.True);

            var first = order.Pairs[0];
            var second = order.Pairs[1];
            Pick(first.Request);
            Pick(second.Receipt);
            ui.CloseUi(desk, PrisonUiKey.Main, worker);
            var useDesk = new Content.Shared.Interaction.InteractUsingEvent(worker, first.Request, desk, MapData.GridCoords);
            SEntMan.EventBus.RaiseLocalEvent(desk, useDesk, true);
            Assert.That(ui.IsUiOpen(desk, PrisonUiKey.Main, worker), Is.True);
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
            if (route == "ramen")
            {
                GetAction("rs-labor-ramen")();
                Assert.That(account.Balance, Is.Zero);
                var original = Place("RS14PrisonRamen");
                Pick(original);
                var staleHeat = GetAction("rs-labor-heat");
                Assert.That(HandSys.TryDrop(worker, original), Is.True);
                var cup = Place("RS14PrisonRamen");
                Pick(cup);
                var solutions = SEntMan.System<SharedSolutionContainerSystem>();
                Assert.That(solutions.TryGetSolution(cup, "food", out var entity, out var contents), Is.True);
                Assert.That(solutions.TryAddReagent(entity!.Value, "Water", 8), Is.True);
                staleHeat();
                Assert.That(contents!.GetTotalPrototypeQuantity("DryRamen") > 0, Is.True);
                Assert.That(contents.GetTotalPrototypeQuantity("HotRamen") == 0, Is.True);
                GetAction("rs-labor-heat")();
                Assert.That(contents.GetTotalPrototypeQuantity("HotRamen") > 0, Is.True);
                Assert.That(contents.GetTotalPrototypeQuantity("DryRamen") == 0, Is.True);
                return;
            }

            if (route == "dice")
            {
                GetAction("rs-labor-die")();
                Assert.That(account.Balance, Is.Zero);
                var die = SEntMan.SpawnAttachedTo("d6Dice", MapData.GridCoords);
                Pick(die);
                var swap = verbs.GetLocalVerbs(die, worker, typeof(InteractionVerb))
                    .Single(v => v.Text == loc.GetString("rs-labor-cheat")).Act!;
                swap();
                swap();
                Assert.That(account.Trust, Is.EqualTo(1));
                var officer = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                SEntMan.EnsureComponent<AccessComponent>(officer);
                Assert.That(SEntMan.System<SharedAccessSystem>().TrySetTags(officer, ["Brig"]), Is.True);
                Assert.That(Open(staff, officer).Rows.Any(row => row.Text.Contains(loc.GetString("rs-labor-confirm"))), Is.False);
                Assert.That(HandSys.TryPickupAnyHand(officer, account.LoadedDie, animate: false), Is.True);
                var confirm = GetAction("rs-labor-confirm", officer);
                confirm();
                confirm();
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

            if (route == "press")
            {
                var stacks = SEntMan.System<SharedStackSystem>();
                void ConsumeSheet()
                {
                    var found = 0;
                    var query = SEntMan.EntityQueryEnumerator<StackComponent>();
                    while (query.MoveNext(out var uid, out _))
                    {
                        if (SEntMan.IsQueuedForDeletion(uid) ||
                            SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID != "SheetSteel1")
                            continue;

                        Assert.That(stacks.GetCount(uid), Is.EqualTo(1));
                        Assert.That(stacks.TryUse(uid, 1), Is.True);
                        found++;
                    }
                    Assert.That(found, Is.EqualTo(1));
                }

                var wrongPair = GetAction("rs-labor-recycle");
                Assert.That(HandSys.TryDrop(worker, wrapper), Is.True);
                var formerWrapper = wrapper;
                wrapper = Place("FoodPacketChocolateTrash");
                Pick(wrapper);
                wrongPair();
                Assert.That(account.Pressed, Is.Zero);
                Assert.That(account.Balance, Is.Zero);
                Assert.That(SEntMan.IsQueuedForDeletion(formerWrapper), Is.False);
                Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                Assert.That(Open(recycler, worker).Details, Does.Contain(loc.GetString("rs-labor-pair-ready")));

                var press = GetAction("rs-labor-recycle");
                press();
                press();
                Assert.That(account.Pressed, Is.EqualTo(1));
                Assert.That(account.Balance, Is.EqualTo(1));
                ConsumeSheet();
                SEntMan.DeleteEntity(bag);
                SEntMan.DeleteEntity(wrapper);
                bag = Place("FoodPacketChipsTrash");
                wrapper = Place("FoodPacketChocolateTrash");
                Pick(bag);
                Pick(wrapper);
                var removed = recycler;
                var oldPage = Open(removed, worker);
                var oldRequest = new PrisonRequest(oldPage.Ticket, 0);
                Assert.That(oldPage.Rows.Single().Enabled, Is.True);
                SEntMan.QueueDeleteEntity(removed);
                Assert.That(labor.HandleRequest(removed, worker, oldRequest).Rows, Is.Empty);
                SEntMan.DeleteEntity(removed);
                Assert.That(labor.HandleRequest(removed, worker, oldRequest).Rows, Is.Empty);
                recycler = Place("RS14PrisonWorkshop");
                Open(recycler, worker);
                labor.HandleRequest(recycler, worker, oldRequest);
                Assert.That(account.Pressed, Is.EqualTo(1));
                Assert.That(account.Balance, Is.EqualTo(1));
                Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                var expired = GetAction("rs-labor-press");
                Assert.That(security.TryChangeStatus(key, SecurityStatus.Discharged, null), Is.True);
                expired();
                Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                Assert.That(security.TryChangeStatus(key, SecurityStatus.Detained, null), Is.True);
                GetAction("rs-labor-press")();
                Assert.That(account.Pressed, Is.EqualTo(2));
                Assert.That(account.Balance, Is.EqualTo(1));
                Assert.That(account.Trust, Is.EqualTo(2));
                Assert.That(Open(recycler, worker).Rows, Is.Empty);
                ConsumeSheet();
                return;
            }

            if (route is "after-cleanup" or "transfer-paid")
            {
                GetAction("rs-labor-recycle")();
                Assert.That(account.Balance, Is.EqualTo(1));
                SEntMan.DeleteEntity(bag);
                SEntMan.DeleteEntity(wrapper);
                bag = Place("FoodPacketChipsTrash");
                wrapper = Place("FoodPacketChocolateTrash");
                Pick(bag);
                Pick(wrapper);
            }

            if (route is "contract" or "after-cleanup" or "transfer" or "transfer-paid" or "live-dna" or "station-return")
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
                var label = account.Recycled ? "rs-labor-deliver-unpaid" : "rs-labor-deliver";
                if (route == "station-return")
                {
                    var prior = GetAction(label);
                    var member = SEntMan.GetComponent<StationMemberComponent>(grid);
                    var away = SEntMan.SpawnAttachedTo(null, MapData.GridCoords);
                    SEntMan.EnsureComponent<StationDataComponent>(away);
                    SEntMan.EnsureComponent<StationRecordsComponent>(away);
                    member.Station = away;
                    prior();
                    member.Station = station;
                    prior();
                    Assert.That(order.Worker, Is.EqualTo(worker));
                    Assert.That(order.Accepted, Is.True);
                    Assert.That(account.EscortDelivered, Is.False);
                    Assert.That(account.Balance, Is.Zero);
                    Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                    Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                }

                if (route is "transfer" or "transfer-paid" or "live-dna")
                {
                    var oldDelivery = GetAction(label);
                    var successor = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                    HandSys.AddHand(successor, "hand_left", HandLocation.Left);
                    SEntMan.EnsureComponent<DnaComponent>(successor).DNA = order.Dna;
                    Assert.That(Open(recycler, successor).Rows, Is.Empty);
                    Assert.That(order.Accepted, Is.True);
                    var duplicate = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                    SEntMan.EnsureComponent<DnaComponent>(duplicate).DNA = order.Dna;
                    var originalWorker = worker;
                    if (route == "live-dna")
                        SEntMan.GetComponent<DnaComponent>(worker).DNA = "other-identity";
                    else
                        SEntMan.DeleteEntity(worker);

                    Assert.That(Open(recycler, successor).Rows, Is.Empty);
                    Assert.That(Open(terminal, duplicate).Rows, Is.Empty);
                    var blocked = Open(terminal, successor);
                    SEntMan.DeleteEntity(duplicate);
                    labor.HandleRequest(terminal, successor, new PrisonRequest(blocked.Ticket, 0));
                    Assert.That(order.Worker, Is.EqualTo(originalWorker));
                    Assert.That(order.Accepted, Is.True);
                    if (route == "live-dna")
                    {
                        oldDelivery();
                        Assert.That(HandSys.IsHolding(originalWorker, bag), Is.True);
                        Assert.That(HandSys.IsHolding(originalWorker, wrapper), Is.True);
                        Assert.That(Open(shop, originalWorker).Rows, Is.Empty);
                    }

                    worker = successor;
                    bag = Place("FoodPacketChipsTrash");
                    wrapper = Place("FoodPacketChocolateTrash");
                    Pick(bag);
                    Pick(wrapper);
                    var page = Open(recycler, worker);
                    Assert.That(page.Rows.Any(row => row.Text.Contains(loc.GetString(label))), Is.False);
                    Assert.That(order.Worker, Is.EqualTo(worker));
                    Assert.That(order.Sponsor.IsValid(), Is.False);
                    Assert.That(order.Escort.IsValid(), Is.False);
                    Assert.That(order.Accepted, Is.False);
                    Assert.That(order.Account, Is.SameAs(account));
                    Assert.That(ledger.Accounts.Count, Is.EqualTo(1));
                    if (route == "live-dna")
                    {
                        SEntMan.GetComponent<DnaComponent>(originalWorker).DNA = order.Dna;
                        Assert.That(Open(terminal, originalWorker).Rows, Is.Empty);
                        Assert.That(order.Worker, Is.EqualTo(successor));
                        SEntMan.DeleteEntity(originalWorker);
                    }
                    GetAction("rs-labor-contract", sponsor)();
                    Assert.That(Open(staff, guard).Rows, Is.Empty);
                    GetAction("rs-labor-accept")();
                    GetAction("rs-labor-escort", guard)();
                    oldDelivery();
                    Assert.That(account.EscortDelivered, Is.False);
                    Assert.That(account.Balance, Is.EqualTo(route == "transfer-paid" ? 1 : 0));
                    Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                    Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                }

                var deliver = GetAction(label);
                Assert.That(access.TrySetTags(guard, []), Is.True);
                deliver();
                Assert.That(account.EscortDelivered, Is.False);
                Assert.That(access.TrySetTags(guard, ["Brig"]), Is.True);
                var staleDelivery = GetAction(label);
                Assert.That(access.TrySetTags(sponsor, []), Is.True);
                staleDelivery();
                Assert.That(account.EscortDelivered, Is.False);
                Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                Assert.That(access.TrySetTags(sponsor, ["Janitor"]), Is.True);

                var oldTeam = GetAction(label);
                GetAction("rs-labor-cancel")();
                Assert.That(order.Sponsor.IsValid(), Is.False);
                Assert.That(order.Escort.IsValid(), Is.False);
                if (route == "contract")
                    Assert.That(Open(recycler, worker).Rows.Any(row => row.Text.Contains(loc.GetString("rs-labor-recycle"))), Is.True);

                var substitute = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                SEntMan.EnsureComponent<AccessComponent>(substitute);
                Assert.That(access.TrySetTags(substitute, ["Janitor"]), Is.True);
                GetAction("rs-labor-contract", substitute)();
                Assert.That(order.Accepted, Is.False);
                GetAction("rs-labor-accept")();
                var relief = SEntMan.SpawnAttachedTo("InteractionTestMob", MapData.GridCoords);
                SEntMan.EnsureComponent<AccessComponent>(relief);
                Assert.That(access.TrySetTags(relief, ["Brig"]), Is.True);
                GetAction("rs-labor-escort", relief)();
                oldTeam();
                Assert.That(account.EscortDelivered, Is.False);
                Assert.That(HandSys.IsHolding(worker, bag), Is.True);
                Assert.That(HandSys.IsHolding(worker, wrapper), Is.True);
                var invalidated = GetAction(label);
                SEntMan.QueueDeleteEntity(route == "contract" ? relief : substitute);
                invalidated();
                Assert.That(account.EscortDelivered, Is.False);
                Assert.That(account.Balance, Is.EqualTo(account.Recycled ? 1 : 0));
                GetAction("rs-labor-cancel")();
                GetAction("rs-labor-contract", sponsor)();
                GetAction("rs-labor-accept")();
                GetAction("rs-labor-escort", guard)();
                GetAction(label)();
                Assert.That(account.EscortDelivered, Is.True);
                Assert.That(Open(staff, sponsor).Rows.Any(row => row.Text.Contains(loc.GetString("rs-labor-contract"))), Is.False);
                Assert.That(order.ContractCompleted, Is.True);
                GetAction("rs-labor-request")();
                Assert.That(order.ReviewRequested, Is.True);
                Assert.That(Open(staff, guard).Details, Does.Contain(loc.GetString("rs-labor-review")));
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
            Assert.That(ledger.Orders[key.Id].Worker, Is.EqualTo(worker));
            Assert.That(ledger.Orders[key.Id].Account, Is.SameAs(account));
            Assert.That(account.Balance, Is.EqualTo(1));
            Assert.That(ledger.Orders[key.Id].ReviewRequested, Is.False);
            Assert.That(ledger.Orders[key.Id].ContractCompleted, Is.False);
            GetAction("rs-labor-raisins")();
            Assert.That(account.Balance, Is.Zero);
        });
    }
}
