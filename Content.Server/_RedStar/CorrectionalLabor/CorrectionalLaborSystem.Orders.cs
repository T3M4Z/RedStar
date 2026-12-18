using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Events;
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
        if (!_records.TryGetRecord<GeneralStationRecord>(key, out var record) || string.IsNullOrWhiteSpace(record.DNA))
        {
            CloseOrder(ledger, key.Id);
            return;
        }

        if (ledger.Orders.TryGetValue(key.Id, out var previous))
        {
            if (previous.Dna == record.DNA)
                return;

            CloseOrder(ledger, key.Id);
        }

        if (!ledger.Accounts.TryGetValue(record.DNA, out var account))
            ledger.Accounts.Add(record.DNA, account = new PrisonAccount());

        var order = new CorrectionalLaborOrder(record.DNA, account);
        ledger.Orders.Add(key.Id, order);
        var ambiguous = false;
        var query = EntityQueryEnumerator<DnaComponent>();
        while (query.MoveNext(out var user, out var dna))
        {
            if (dna.DNA == record.DNA && _station.GetOwningStation(user) == ev.Station)
            {
                if (account.Filed && !EntityManager.IsQueuedForDeletion(user))
                {
                    ambiguous |= order.Worker.IsValid();
                    order.Worker = user;
                }

                _popup.PopupEntity(Loc.GetString("rs-labor-offer"), user, user);
            }
        }

        if (ambiguous)
            order.Worker = default;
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

    private bool MatchesWorker(EntityUid user, CorrectionalLaborOrder order)
    {
        if (!TryComp<DnaComponent>(user, out var dna) || dna.DNA != order.Dna)
            return false;

        if (!order.Worker.IsValid() || order.Worker == user || TerminatingOrDeleted(order.Worker))
            return true;

        // A trip to another grid or a temporarily missing DNA component is not a handover.
        // Leave unfiled papers bound to the original body until reissue is safe.
        return order.Account.Filed && TryComp<DnaComponent>(order.Worker, out var previous) &&
               !string.IsNullOrWhiteSpace(previous.DNA) && previous.DNA != order.Dna;
    }

    // A filed order has no more paperwork to reissue. Bind its successor only
    // on a validated visit, never while enumerating staff options or verbs.
    private bool TryBindFiledWorker(EntityUid actor, EntityUid station, CorrectionalLaborOrder order)
    {
        if (!order.Account.Filed || order.Worker == actor)
            return true;

        var query = EntityQueryEnumerator<DnaComponent>();
        while (query.MoveNext(out var other, out var dna))
        {
            if (other != actor && dna.DNA == order.Dna && !TerminatingOrDeleted(other) &&
                !EntityManager.IsQueuedForDeletion(other) && _station.GetOwningStation(other) == station)
                return false;
        }

        order.CancelContract();
        order.Worker = actor;
        order.Revision++;
        return true;
    }

    private void Issue(EntityUid desk, EntityUid user, CorrectionalLaborOrder order)
    {
        if (_timing.CurTime < order.ReissueAt)
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-wait"), user, user);
            return;
        }

        ClearPapers(order);
        order.Worker = user;
        order.Revision++;
        order.ReissueAt = _timing.CurTime + TimeSpan.FromSeconds(60);
        var coords = Transform(desk).Coordinates;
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
        if (order.Worker != user || order.Account.Filed)
            return;

        for (var i = 0; i < order.Pairs.Count; i++)
        {
            var (request, receipt) = order.Pairs[i];
            if (!CanSubmit(user, request) || !CanSubmit(user, receipt))
                continue;

            order.Pairs.RemoveAt(i);
            QueueDel(request);
            QueueDel(receipt);
            order.Revision++;
            if (order.Pairs.Count > 0)
                _popup.PopupEntity(Loc.GetString("rs-labor-one"), user, user);
            else
            {
                order.Account.Filed = true;
                order.Account.Balance += 2;
                ShowBalance(user, order.Account);
            }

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
