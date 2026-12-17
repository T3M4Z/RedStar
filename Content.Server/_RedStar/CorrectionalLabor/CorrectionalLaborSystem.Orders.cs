using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Events;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    private static readonly (EntProtoId Request, EntProtoId Receipt)[] Paperwork =
    {
        ("RS14RequestInfirmary", "RS14ReceiptGauze"),
        ("RS14RequestKitchen", "RS14ReceiptFlour"),
        ("RS14RequestBotany", "RS14ReceiptSeeds"),
    };

    private void OnRecordModified(ref RecordModifiedEvent ev)
    {
        var key = ev.Key;
        if (!_records.TryGetRecord<CriminalRecord>(key, out var criminal) ||
            criminal.Status != SecurityStatus.Detained)
        {
            if (TryComp<CorrectionalLaborLedgerComponent>(ev.Station, out var existing))
                CloseOrder(existing, key.Id);
            return;
        }

        var ledger = EnsureComp<CorrectionalLaborLedgerComponent>(ev.Station);
        if (ledger.Completed.Contains(key.Id) || !ledger.Orders.TryAdd(key.Id, new CorrectionalLaborOrder()))
            return;

        if (!_records.TryGetRecord<GeneralStationRecord>(key, out var record) || string.IsNullOrWhiteSpace(record.DNA))
            return;

        var query = EntityQueryEnumerator<DnaComponent>();
        while (query.MoveNext(out var user, out var dna))
        {
            if (dna.DNA == record.DNA && _station.GetOwningStation(user) == ev.Station)
                _popup.PopupEntity(Loc.GetString("rs-labor-offer"), user, user);
        }
    }

    private void OnRecordRemoved(ref RecordRemovedEvent ev)
    {
        if (TryComp<CorrectionalLaborLedgerComponent>(ev.Station, out var ledger))
            CloseOrder(ledger, ev.Key.Id);
    }

    private void CloseOrder(CorrectionalLaborLedgerComponent ledger, uint id)
    {
        if (ledger.Orders.Remove(id, out var order))
            ClearPapers(order);
    }

    private void ClearPapers(CorrectionalLaborOrder order)
    {
        foreach (var (request, receipt) in order.Pairs)
        {
            if (!TerminatingOrDeleted(request))
                QueueDel(request);
            if (!TerminatingOrDeleted(receipt))
                QueueDel(receipt);
        }

        order.Pairs.Clear();
    }

    private void AddPersonalVerbs(EntityUid user, DnaComponent dna, GetVerbsEvent<InteractionVerb> args)
    {
        if (args.User != user || !args.CanAccess || !args.CanInteract || !args.CanComplexInteract ||
            args.Hands == null || _station.GetOwningStation(user) is not { } station ||
            !TryComp<CorrectionalLaborLedgerComponent>(station, out var ledger) ||
            ledger.Orders.Count == 0 || !TryGetDetaineeRecord(user, user, out var key) ||
            !ledger.Orders.TryGetValue(key.Id, out var order))
            return;

        if (order.Worker.IsValid() && order.Worker != user && !TerminatingOrDeleted(order.Worker))
            return;

        // The server rebuilds the menu when executing a verb. Also validate captured
        // orders so a previous detention cannot pay out after release and re-arrest.
        void Add(string label, Action action)
        {
            args.Verbs.Add(new InteractionVerb
            {
                Text = Loc.GetString(label),
                Act = () =>
                {
                    if (TryGetDetaineeRecord(user, user, out var current) && current.Equals(key) &&
                        ledger.Orders.TryGetValue(key.Id, out var active) && active == order &&
                        !ledger.Completed.Contains(key.Id))
                        action();
                },
            });
        }

        void Redeem(EntProtoId reward)
        {
            if (order.Worker != user || !order.Ready || !ledger.Completed.Add(key.Id))
                return;

            CloseOrder(ledger, key.Id);
            GiveReward(user, reward);
        }

        if (order.Ready && order.Worker == user)
        {
            Add("rs-labor-pay-chocolate", () => Redeem("FoodSnackChocolate"));
            Add("rs-labor-pay-raisins", () => Redeem("FoodSnackRaisins"));
            return;
        }

        if (order.Pairs.Count > 0 && order.Worker == user)
            Add("rs-labor-file", () => FilePair(user, order));

        Add(order.Worker.IsValid() ? "rs-labor-reissue" : "rs-labor-start", () => Issue(user, order));
    }

    private void Issue(EntityUid user, CorrectionalLaborOrder order)
    {
        if (_timing.CurTime < order.ReissueAt)
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-wait"), user, user);
            return;
        }

        ClearPapers(order);
        order.Worker = user;
        order.Ready = false;
        order.ReissueAt = _timing.CurTime + TimeSpan.FromSeconds(60);
        var coords = Transform(user).Coordinates;
        var first = _random.Next(Paperwork.Length);
        var second = (first + 1 + _random.Next(Paperwork.Length - 1)) % Paperwork.Length;
        var a = Paperwork[first];
        var b = Paperwork[second];
        var requestA = SpawnAtPosition(a.Request, coords);
        var requestB = SpawnAtPosition(b.Request, coords);
        var receiptB = SpawnAtPosition(b.Receipt, coords);
        var receiptA = SpawnAtPosition(a.Receipt, coords);
        order.Pairs.Add((requestA, receiptA));
        order.Pairs.Add((requestB, receiptB));
        _popup.PopupEntity(Loc.GetString("rs-labor-issued"), user, user);
    }

    private void FilePair(EntityUid user, CorrectionalLaborOrder order)
    {
        if (order.Worker != user || order.Ready)
            return;

        for (var i = 0; i < order.Pairs.Count; i++)
        {
            var (request, receipt) = order.Pairs[i];
            if (!CanSubmit(user, request) || !CanSubmit(user, receipt))
                continue;

            order.Pairs.RemoveAt(i);
            QueueDel(request);
            QueueDel(receipt);
            order.Ready = order.Pairs.Count == 0;
            _popup.PopupEntity(Loc.GetString(order.Ready ? "rs-labor-ready" : "rs-labor-one"), user, user);
            return;
        }

        _popup.PopupEntity(Loc.GetString("rs-labor-wrong"), user, user);
    }

    private bool CanSubmit(EntityUid user, EntityUid item)
    {
        return !TerminatingOrDeleted(item) && !EntityManager.IsQueuedForDeletion(item) &&
               _hands.IsHolding(user, item) && _hands.CanDrop(user, item);
    }
}
