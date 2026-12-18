using Content.Shared.StationRecords.Events;
using Content.Server.Hands.Systems;
using Content.Server.Popups;
using Content.Server.Station.Systems;
using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Systems;
using Content.Shared.Dice;
using Content.Shared.Interaction;
using Content.Shared._RedStar.CorrectionalLabor;
using Content.Shared.Verbs;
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
        Subs.BuiEvents<CorrectionalLaborStationComponent>(PrisonUiKey.Main, subs =>
        {
            subs.Event<PrisonRequest>(OnRequest);
            subs.Event<BoundUIClosedEvent>(OnClosed);
        });
        SubscribeLocalEvent<CorrectionalLaborStationComponent, InteractUsingEvent>(OnUseItem);
        SubscribeLocalEvent<DiceComponent, GetVerbsEvent<InteractionVerb>>(AddDieVerb);
        SubscribeLocalEvent<RecordModifiedEvent>(OnRecordModified);
        SubscribeLocalEvent<RecordRemovedEvent>(OnRecordRemoved);
    }

    // ActivatableUI handles empty-hand activation. Bring up the same window with both hands full.
    private void OnUseItem(EntityUid uid, CorrectionalLaborStationComponent component, InteractUsingEvent args)
    {
        if (args.Handled || !Transform(uid).Anchored || !_blocker.CanComplexInteract(args.User) ||
            !_interaction.InRangeAndAccessible(args.User, uid))
            return;

        args.Handled = _ui.TryOpenUi(uid, PrisonUiKey.Main, args.User);
    }

    private (EntityUid? Bag, EntityUid? Wrapper) FindMaterials(EntityUid user)
    {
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

        return (salty, sweet);
    }

    private void Recycle(EntityUid device, EntityUid user, CorrectionalLaborOrder order, bool supervised,
        (EntityUid? Bag, EntityUid? Wrapper) materials)
    {
        var account = order.Account;
        var machine = Comp<CorrectionalLaborStationComponent>(device);
        var produce = machine.RecoveredProduct != null && account.Pressed < machine.BatchLimit;
        if (supervised ? account.EscortDelivered : account.Recycled && !produce)
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-complete"), user, user);
            return;
        }

        if (materials.Bag is not { } bag || materials.Wrapper is not { } wrapper ||
            !CanSubmit(user, bag) || !CanSubmit(user, wrapper))
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-missing"), user, user);
            return;
        }

        // Accept and consume one physical pair in a single server action. No partial deposits.
        QueueDel(bag);
        QueueDel(wrapper);
        if (produce && machine.RecoveredProduct is { } product)
        {
            account.Pressed++;
            SpawnAtPosition(product, Transform(device).Coordinates);
        }

        if (!account.Recycled)
        {
            account.Recycled = true;
            account.Balance++;
        }

        if (supervised)
        {
            account.EscortDelivered = true;
            order.ContractCompleted = true;
        }

        order.CancelContract();
        order.Revision++;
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
