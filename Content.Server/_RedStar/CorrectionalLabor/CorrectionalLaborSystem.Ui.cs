using Content.Shared._RedStar.CorrectionalLabor;
using Content.Shared.ActionBlocker;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.StationRecords;
using Robust.Server.GameObjects;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private ActionBlockerSystem _blocker = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    private int _nextTicket;

    private void OnClosed(Entity<CorrectionalLaborStationComponent> ent, ref BoundUIClosedEvent args)
    {
        ent.Comp.Sessions.Remove(args.Actor);
    }

    private void OnRequest(Entity<CorrectionalLaborStationComponent> ent, ref PrisonRequest args)
    {
        var page = HandleRequest(ent.Owner, args.Actor, args);
        _ui.ServerSendUiMessage(ent.Owner, PrisonUiKey.Main, page, args.Actor);
    }

    public PrisonPage HandleRequest(EntityUid device, EntityUid actor, PrisonRequest request)
    {
        if (TerminatingOrDeleted(device) || EntityManager.IsQueuedForDeletion(device) ||
            TerminatingOrDeleted(actor) || EntityManager.IsQueuedForDeletion(actor) ||
            !TryComp<CorrectionalLaborStationComponent>(device, out var comp))
            return new PrisonPage(0) { Details = Loc.GetString("rs-labor-range") };

        comp.Sessions.Remove(actor, out var previous);
        if (!_ui.IsUiOpen(device, PrisonUiKey.Main, actor) || !Transform(device).Anchored ||
            !_blocker.CanInteract(actor, device) || !_blocker.CanComplexInteract(actor) ||
            !_interaction.InRangeAndAccessible(actor, device) ||
            _station.GetOwningStation(device) is not { } station ||
            _station.GetOwningStation(actor) != station)
            return new PrisonPage(0) { Details = Loc.GetString("rs-labor-range") };

        // Recreate options from current server data. An old index must never select a new inmate or product.
        var current = BuildPage(device, comp.Device, actor, station, request.Index < 0);
        if (request.Index >= 0)
        {
            var index = request.Index;
            if (previous != null && previous.Page.Ticket == request.Ticket &&
                index < previous.Choices.Count && index < current.Choices.Count &&
                previous.Choices[index] is { Execute: not null } old &&
                current.Choices[index] is { Execute: { } execute } fresh &&
                old.Order == fresh.Order && old.Revision == fresh.Revision && old.Label == fresh.Label &&
                old.Item == fresh.Item && previous.Materials == current.Materials)
            {
                execute();
                current = BuildPage(device, comp.Device, actor, station, false);
            }
            else
                current.Page.Details = Loc.GetString("rs-labor-expired") + "\n" + current.Page.Details;
        }

        comp.Sessions[actor] = current;
        return current.Page;
    }

    private PrisonSession BuildPage(EntityUid device, PrisonDevice kind, EntityUid actor, EntityUid station,
        bool allowHandover)
    {
        var session = new PrisonSession(++_nextTicket);
        var page = session.Page;
        page.Details = Loc.GetString("rs-labor-denied");
        if (!TryComp<CorrectionalLaborLedgerComponent>(station, out var ledger))
            return session;

        if (kind == PrisonDevice.Staff)
        {
            StaffPage(actor, ledger, station, session);
            return session;
        }

        if (!TryGetDetaineeRecord(device, actor, out var key) ||
            !ledger.Orders.TryGetValue(key.Id, out var order) || !MatchesWorker(actor, order) ||
            order.Account.Filed && order.Worker != actor &&
            (!allowHandover || !TryBindFiledWorker(actor, station, order)))
            return session;

        var account = order.Account;
        page.Summary = Loc.GetString("rs-labor-summary", ("balance", account.Balance), ("trust", account.Trust));
        page.Details = Progress(order);
        void Add(string label, Action act) => AddChoice(session, order, label, act);

        switch (kind)
        {
            case PrisonDevice.Desk:
                if (!account.Filed)
                {
                    page.Details += "\n" + Loc.GetString("rs-labor-issued");
                    if (order.Pairs.Count > 0 && order.Worker == actor)
                        Add("rs-labor-file", () => FilePair(actor, order));

                    Add(order.Worker.IsValid() ? "rs-labor-reissue" : "rs-labor-start",
                        () => Issue(device, actor, order));
                    if (_timing.CurTime < order.ReissueAt)
                        page.Details += "\n" + Loc.GetString("rs-labor-wait");
                }
                break;
            case PrisonDevice.Terminal:
                page.Details += "\n" + Loc.GetString("rs-labor-guide");
                AddContract(actor, order, Add);
                break;
            case PrisonDevice.Recycler:
                var machine = Comp<CorrectionalLaborStationComponent>(device);
                var remaining = machine.RecoveredProduct == null ? 0 : Math.Max(0, machine.BatchLimit - account.Pressed);
                if (machine.RecoveredProduct != null)
                    page.Details += "\n" + Loc.GetString("rs-labor-press-info", ("left", remaining));
                if (account.Recycled && remaining == 0 && !order.Sponsor.IsValid())
                {
                    page.Details += "\n" + Loc.GetString("rs-labor-complete");
                    break;
                }
                session.Materials = FindMaterials(actor);
                if (session.Materials.Bag == null || session.Materials.Wrapper == null)
                    page.Details += "\n" + Loc.GetString("rs-labor-missing");
                else
                    page.Details += "\n" + Loc.GetString("rs-labor-pair-ready");
                if (!order.Sponsor.IsValid())
                    Add(account.Recycled ? "rs-labor-press" : "rs-labor-recycle", () => Recycle(device, actor, order, false, session.Materials));
                else if (order.Escort.IsValid())
                    Add(account.Recycled ? "rs-labor-deliver-unpaid" : "rs-labor-deliver", () => Deliver(device, actor, order, session.Materials));
                else
                    page.Details += "\n" + Loc.GetString("rs-labor-active");
                break;
            case PrisonDevice.Heater:
                page.Details = Loc.GetString("rs-labor-heat-help");
                foreach (var cup in _hands.EnumerateHeld(actor))
                {
                    if (MetaData(cup).EntityPrototype?.ID is not ("DrinkRamen" or "RS14PrisonRamen") || !CanSubmit(actor, cup))
                        continue;

                    AddChoice(session, order, "rs-labor-heat", () =>
                    {
                        if (_solutions.TryGetSolution(cup, "food", out var solution, out _))
                            _solutions.SetTemperature(solution.Value, 343.15f);
                    }, item: cup);
                    break;
                }
                break;
            case PrisonDevice.Shop:
                page.Details = Loc.GetString("rs-labor-shop-help");
                AddShop(device, actor, order, session);
                break;
        }

        return session;
    }

    private void AddChoice(PrisonSession session, CorrectionalLaborOrder order, string label,
        Action? execute, string? icon = null, string prefix = "", string suffix = "", EntityUid? item = null)
    {
        session.Page.Rows.Add(new PrisonRow(prefix + Loc.GetString(label) + suffix, icon, execute != null));
        session.Choices.Add(new PrisonChoice(order, order.Revision, label, execute, item));
    }

    private string Progress(CorrectionalLaborOrder order)
    {
        var account = order.Account;
        var count = account.Filed ? 2 : order.Pairs.Count == 1 ? 1 : 0;
        var status = account.Cheated ? "rs-labor-violation" :
            order.ReviewRequested ? "rs-labor-review" :
            order.ContractCompleted ? "rs-labor-eligible" :
            order.Escort.IsValid() ? "rs-labor-trip" :
            order.Accepted ? "rs-labor-await" :
            order.Sponsor.IsValid() ? "rs-labor-invite" : "rs-labor-free";
        return Loc.GetString("rs-labor-progress", ("count", count), ("clean", account.Recycled ? 1 : 0)) +
               "\n" + Loc.GetString(status, ("trust", account.Trust));
    }

    private void StaffPage(EntityUid actor, CorrectionalLaborLedgerComponent ledger, EntityUid station,
        PrisonSession session)
    {
        var tags = _access.FindAccessTags(actor);
        var security = tags.Contains("Brig");
        if ((!security && !tags.Contains("Janitor")) || TryGetDetaineeRecord(actor, actor, out _))
        {
            session.Page.Details = Loc.GetString("rs-labor-restricted");
            return;
        }

        session.Page.Summary = Loc.GetString("rs-labor-roster");
        session.Page.Details = Loc.GetString("rs-labor-staff-help");
        foreach (var (id, order) in ledger.Orders)
        {
            if (!_records.TryGetRecord<GeneralStationRecord>(new StationRecordKey(id, station), out var record))
                continue;

            var name = record.Name + " #" + id;
            session.Page.Details += "\n\n" + name;
            if (security)
            {
                session.Page.Details += " · " + Loc.GetString("rs-labor-trust", ("trust", order.Account.Trust)) +
                                        "\n" + Progress(order);
                AddEvidence(actor, station, session, order, name);
            }

            var worker = order.Worker;
            if (!worker.IsValid() || TerminatingOrDeleted(worker) || EntityManager.IsQueuedForDeletion(worker) ||
                !MatchesWorker(worker, order) ||
                !TryGetDetaineeRecord(actor, worker, out var current) || current.Id != id)
                continue;

            AddStaffVerbs(actor, worker, order,
                (label, action) => AddChoice(session, order, label, action, prefix: name + " · "));
        }
    }
}
