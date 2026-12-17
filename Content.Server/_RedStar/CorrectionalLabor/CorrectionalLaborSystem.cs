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
            Text = Loc.GetString("rs-labor-chocolate"),
            Act = () => Submit(uid, user, "FoodSnackChocolate"),
        });
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("rs-labor-raisins"),
            Act = () => Submit(uid, user, "FoodSnackRaisins"),
        });
    }

    private void Submit(EntityUid site, EntityUid user, EntProtoId reward)
    {
        if (!TryGetDetaineeRecord(site, user, out var key))
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-denied"), site, user);
            return;
        }

        // All work sites on the station share one allowance per crew record.
        var ledger = EnsureComp<CorrectionalLaborLedgerComponent>(key.OriginStation);
        if (ledger.Completed.Contains(key.Id))
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-complete"), site, user);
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
            _popup.PopupEntity(Loc.GetString("rs-labor-missing"), site, user);
            return;
        }

        if (!ledger.Completed.Add(key.Id))
            return;

        QueueDel(bag);
        QueueDel(wrapper);
        CloseOrder(ledger, key.Id);
        GiveReward(user, reward);
    }

    private void GiveReward(EntityUid user, EntProtoId reward)
    {
        SpawnAtPosition(reward, Transform(user).Coordinates);
        _popup.PopupEntity(Loc.GetString("rs-labor-success"), user, user);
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
