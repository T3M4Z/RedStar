using Content.Server.Hands.Systems;
using Content.Server.Popups;
using Content.Server.Station.Systems;
using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Events;
using Content.Shared.StationRecords.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem : EntitySystem
{
    [Dependency] private ServerStationSystem _station = default!;
    [Dependency] private StationRecordsSystem _records = default!;
    [Dependency] private HandsSystem _hands = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CorrectionalLaborStationComponent, GetVerbsEvent<InteractionVerb>>(AddVerbs);
        SubscribeLocalEvent<DnaComponent, GetVerbsEvent<InteractionVerb>>(AddPersonalVerbs);
        SubscribeLocalEvent<RecordModifiedEvent>(OnRecordModified);
        SubscribeLocalEvent<RecordRemovedEvent>(OnRecordRemoved);
    }

    private void AddVerbs(EntityUid uid, CorrectionalLaborStationComponent component, GetVerbsEvent<InteractionVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract || !Transform(uid).Anchored)
            return;

        var user = args.User;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("rs-labor-recycle"),
            Act = () =>
            {
                if (!TerminatingOrDeleted(uid) && Transform(uid).Anchored &&
                    _interaction.InRangeUnobstructed(user, uid) &&
                    TryGetDetaineeRecord(uid, user, out var key) &&
                    TryComp<CorrectionalLaborLedgerComponent>(key.OriginStation, out var ledger) &&
                    ledger.Orders.TryGetValue(key.Id, out var order) &&
                    MatchesWorker(user, order))
                {
                    if (order.Sponsor.IsValid())
                        _popup.PopupEntity(Loc.GetString("rs-labor-active"), user, user);
                    else
                        Recycle(user, order, false);
                }
                else
                    _popup.PopupEntity(Loc.GetString("rs-labor-denied"), user, user);
            },
        });
    }

    private void Recycle(EntityUid user, CorrectionalLaborOrder order, bool supervised)
    {
        var account = order.Account;
        if (account.Recycled)
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-complete"), user, user);
            return;
        }

        EntityUid? salty = null;
        EntityUid? sweet = null;
        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (TerminatingOrDeleted(item) || EntityManager.IsQueuedForDeletion(item) || !_hands.CanDrop(user, item))
                continue;

            switch (MetaData(item).EntityPrototype?.ID)
            {
                case "FoodPacketChipsTrash" or "FoodPacketBoritosTrash" or "FoodPacketCheesieTrash":
                    salty ??= item;
                    break;
                case "FoodPacketChocolateTrash" or "FoodPacketEnergyTrash" or "FoodPacketCnDsTrash":
                    sweet ??= item;
                    break;
            }
        }

        if (salty is not { } bag || sweet is not { } wrapper)
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-missing"), user, user);
            return;
        }

        account.Recycled = true;
        order.ContractCompleted = supervised;
        account.Balance++;
        order.CancelContract();
        order.Revision++;
        QueueDel(bag);
        QueueDel(wrapper);
        ShowBalance(user, account);
        if (supervised)
            _popup.PopupEntity(Loc.GetString("rs-labor-eligible"), user, user);
    }

    /// <summary>
    /// Resolve the participant at the work site without requiring a confiscated ID.
    /// This checks the current status only, not continuous detention or physical custody.
    /// </summary>
    public bool TryGetDetaineeRecord(EntityUid workSite, EntityUid actor, out StationRecordKey key)
    {
        key = StationRecordKey.Invalid;
        if (_station.GetOwningStation(workSite) is not { } station ||
            _station.GetOwningStation(actor) != station ||
            !TryComp<DnaComponent>(actor, out var dna) ||
            string.IsNullOrWhiteSpace(dna.DNA))
            return false;

        // A visible name or security icon can refer to a different crew member.
        // Reject ambiguous matches even if only one of the records is detained.
        StationRecordKey? match = null;
        foreach (var (id, general) in _records.GetRecordsOfType<GeneralStationRecord>(station))
        {
            if (general.DNA != dna.DNA)
                continue;

            if (match != null)
                return false;

            match = new StationRecordKey(id, station);
        }

        if (match is not { } candidate ||
            !_records.TryGetRecord<CriminalRecord>(candidate, out var criminal) ||
            criminal.Status != SecurityStatus.Detained)
            return false;

        key = candidate;
        return true;
    }
}
