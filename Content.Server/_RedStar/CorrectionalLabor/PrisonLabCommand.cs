using Content.Server.Administration;
using Content.Server.CriminalRecords.Systems;
using Content.Server.Mind;
using Content.Server.Sandbox;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Administration;
using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Components;
using Robust.Shared.Console;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;

namespace Content.Server._RedStar.CorrectionalLabor;

[AdminCommand(AdminFlags.Debug | AdminFlags.Fun)]
public sealed partial class PrisonLabCommand : IConsoleCommand
{
    [Dependency] private IEntityManager _entities = default!;

    public string Command => "prisonlab";
    public string Description => Loc.GetString("cmd-prisonlab-desc");
    public string Help => Loc.GetString("cmd-prisonlab-help");

    public void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player?.AttachedEntity is not { } body ||
            !_entities.System<SandboxSystem>().IsSandboxEnabled ||
            !_entities.System<CorrectionalLaborSystem>().RunLab(shell.Player.UserId, body, args, out var report))
        {
            shell.WriteError(Loc.GetString("rs-labor-sandbox"));
            shell.WriteLine(Help);
            return;
        }

        shell.WriteLine(report ?? Loc.GetString("rs-labor-lab"));
    }
}

[RegisterComponent]
public sealed partial class PrisonTestComponent : Component
{
    public NetUserId OwnerId;
    public EntityUid Original;
    public readonly HashSet<EntityUid> Roots = new();
    public readonly HashSet<EntityUid> InitialChildren = new();
    public readonly List<PrisonTestInmate> Inmates = new();
    public int Selected;
    public EntityUid Guard;
    public EntityUid Janitor;
}

public sealed record PrisonTestInmate(EntityUid Body, StationRecordKey Key, string Dna)
{
    public readonly HashSet<EntityUid> Items = new();
}

public sealed partial class CorrectionalLaborSystem
{
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedAccessSystem _tags = default!;
    [Dependency] private CriminalRecordsSystem _security = default!;

    // Server console command only. No UI message accepts a target UID, station key or balance.
    internal bool RunLab(NetUserId owner, EntityUid body, string[] args)
        => RunLab(owner, body, args, out _);

    internal bool RunLab(NetUserId owner, EntityUid body, string[] args, out string? report)
    {
        report = null;
        if (args.Length == 0)
            return false;

        PrisonTestComponent? lab = null;
        var labs = EntityQueryEnumerator<PrisonTestComponent>();
        EntityUid controller = default;
        while (labs.MoveNext(out var uid, out var current))
        {
            if (current.OwnerId == owner && !EntityManager.IsQueuedForDeletion(uid))
            {
                controller = uid;
                lab = current;
                break;
            }
        }

        if (lab == null)
            return args[0] == "setup" && (args.Length == 1 ||
                args.Length == 2 && args[1] is "single" or "common" or "full") &&
                SetupLab(owner, body, args.Length == 1 ? "legacy" : args[1]);

        if (args is ["select", "1" or "2"])
        {
            var index = args[1] == "1" ? 0 : 1;
            if (index >= lab.Inmates.Count)
                return false;

            lab.Selected = index;
            report = lab.Inmates[index].Dna;
            return true;
        }

        if (args.Length != (args[0] == "balance" ? 2 : 1))
            return false;

        var inmate = lab.Inmates[lab.Selected];

        var target = args[0] switch
        {
            "worker" => inmate.Body,
            "guard" => lab.Guard,
            "janitor" => lab.Janitor,
            "back" => lab.Original,
            _ => EntityUid.Invalid,
        };
        if (target.IsValid())
        {
            var minds = EntityManager.System<MindSystem>();
            if (TerminatingOrDeleted(target) || EntityManager.IsQueuedForDeletion(target) ||
                target != body && (HasComp<ActorComponent>(target) || minds.TryGetMind(target, out _, out _)))
                return false;

            minds.ControlMob(owner, target);
            return true;
        }

        var station = inmate.Key.OriginStation;
        if (!TryComp<CorrectionalLaborLedgerComponent>(station, out var ledger) || !OwnsTestRecord(inmate, ledger))
            return false;

        switch (args[0])
        {
            case "status" when args.Length == 1:
                if (!ledger.Accounts.TryGetValue(inmate.Dna, out var account))
                    return false;

                var summary = inmate.Dna + "\n" +
                    Loc.GetString("rs-labor-lab-output",
                        ("selected", lab.Selected + 1), ("total", lab.Inmates.Count),
                        ("batches", account.Pressed), ("escorted", account.EscortDelivered ? 1 : 0)) +
                    "\n" + Loc.GetString("rs-labor-summary", ("balance", account.Balance), ("trust", account.Trust));
                if (!ledger.Orders.TryGetValue(inmate.Key.Id, out var active))
                {
                    report = summary + "\n" + Loc.GetString("rs-labor-lab-inactive");
                    return true;
                }

                if (active.Account != account)
                    return false;

                report = summary + "\n" + Progress(active);
                return true;
            case "release":
                return SafeLabIssues(inmate, ledger, false) &&
                       _security.TryChangeStatus(inmate.Key, SecurityStatus.Discharged, null);
            case "detain":
                return DetainLab(inmate);
            case "cleanup":
                // Require a separate return step so an interrupted transfer cannot delete the owner.
                if (body != lab.Original || !CleanupLab(controller, lab, ledger))
                    return false;

                report = Loc.GetString("rs-labor-lab-clean");
                return true;
            case "reset":
                if (!SafeLabIssues(inmate, ledger, true))
                    return false;

                if (ledger.Orders.ContainsKey(inmate.Key.Id) &&
                    !_security.TryChangeStatus(inmate.Key, SecurityStatus.Discharged, null))
                    return false;

                RemoveLabItems(inmate.Items);
                ledger.Accounts.Remove(inmate.Dna);
                return DetainLab(inmate);
            case "balance" when args.Length == 2 && int.TryParse(args[1], out var value) &&
                                     value is >= 0 and <= 3 && ledger.Orders.TryGetValue(inmate.Key.Id, out var order):
                order.Account.Balance = value;
                order.Revision++;
                return true;
            default:
                return false;
        }
    }

    private bool SetupLab(NetUserId owner, EntityUid body, string mode)
    {
        if (_station.GetOwningStation(body) is not { } station || !HasComp<StationRecordsComponent>(station) ||
            Transform(body).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var mapGrid))
            return false;

        var center = _map.AlignToGrid(Transform(body).Coordinates);
        EntityCoordinates At(int x, int y) => center.Offset(new System.Numerics.Vector2(x, y));
        for (var x = -2; x <= 2; x++)
        for (var y = -2; y <= 2; y++)
        {
            if (_map.GetTileRef(grid, mapGrid, At(x, y)).Tile.IsEmpty)
                return false;

            foreach (var existing in _map.GetAnchoredEntities(grid, mapGrid, At(x, y)))
            {
                if (TryComp<PhysicsComponent>(existing, out var physics) && physics.CanCollide)
                    return false;
            }
        }

        var lab = EnsureComp<PrisonTestComponent>(SpawnAtPosition(null, center));
        EntityUid Place(string prototype, int x, int y)
        {
            var entity = SpawnAtPosition(prototype, At(x, y));
            lab.Roots.Add(entity);
            return entity;
        }

        // Open south side for the escort. No map files or round-start station templates are changed.
        for (var x = -2; x <= 2; x++)
        for (var y = -2; y <= 2; y++)
        {
            if (Math.Abs(x) != 2 && Math.Abs(y) != 2 || x == 0 && y == -2)
                continue;

            var prototype = (x, y) switch
            {
                (-1, 2) => "RS14PrisonDesk",
                (0, 2) => "RS14PrisonTerminal",
                (1, 2) => "RS14PrisonShop",
                (-2, 0) => "RS14PrisonHeater",
                (2, 0) => mode == "legacy" ? "RS14CorrectionalLaborStation" : "RS14PrisonWorkshop",
                (1, -2) => "RS14PrisonStaff",
                _ => "Grille",
            };
            Place(prototype, x, y);
        }

        Place("DrinkWaterBottleFull", -1, 0);
        Place("RS14PrisonRamen", -1, 0);
        var batches = mode switch { "legacy" => 1, "single" => 2, _ => 4 };
        for (var batch = 0; batch < batches; batch++)
        {
            Place("FoodPacketChipsTrash", 1, 0);
            Place("FoodPacketChocolateTrash", 1, -1);
        }
        lab.OwnerId = owner;
        lab.Original = body;
        if (mode is "full" or "legacy")
        {
            lab.Janitor = Place("MobHuman", -1, -1);
            lab.Guard = Place("MobHuman", 1, -1);
            EnsureComp<AccessComponent>(lab.Janitor);
            EnsureComp<AccessComponent>(lab.Guard);
            _tags.TrySetTags(lab.Janitor, ["Janitor"]);
            _tags.TrySetTags(lab.Guard, ["Brig"]);
        }

        for (var i = 0; i < (mode is "single" or "legacy" ? 1 : 2); i++)
        {
            var worker = Place("MobHuman", i, 1);
            var id = "PrisonTest-" + GetNetEntity(worker);
            var dna = EnsureComp<DnaComponent>(worker);
            dna.DNA = id;
            Dirty(worker, dna);
            var key = _records.AddRecordEntry<GeneralStationRecord>(station,
                new GeneralStationRecord { Name = id, DNA = id, JobPrototype = "Passenger" });
            _records.AddRecordEntry(key, new CriminalRecord());
            var inmate = new PrisonTestInmate(worker, key, id);
            lab.Inmates.Add(inmate);
            if (!DetainLab(inmate))
                return false;
        }

        // Remember the original body parts and internal entities, never later inventory.
        foreach (var child in LabChildren(lab.Roots))
            lab.InitialChildren.Add(child);
        return true;
    }

    private bool DetainLab(PrisonTestInmate inmate)
    {
        if (!_security.TryChangeStatus(inmate.Key, SecurityStatus.Detained, null) ||
            !TryComp<CorrectionalLaborLedgerComponent>(inmate.Key.OriginStation, out var ledger) ||
            !ledger.Accounts.TryGetValue(inmate.Dna, out var account))
            return false;

        account.LabItems = inmate.Items;
        return true;
    }

    private bool OwnsTestRecord(PrisonTestInmate inmate, CorrectionalLaborLedgerComponent ledger)
    {
        return _records.TryGetRecord<GeneralStationRecord>(inmate.Key, out var record) &&
               record.DNA == inmate.Dna && ledger.Accounts.TryGetValue(inmate.Dna, out var account) &&
               account.LabItems == inmate.Items;
    }

    private HashSet<EntityUid> LabChildren(HashSet<EntityUid> roots)
    {
        // Sandbox command only. Include paused entities and nested inventory.
        var children = new HashSet<EntityUid>();
        if (roots.Count == 0)
            return children;

        var query = AllEntityQuery<TransformComponent>();
        while (query.MoveNext(out var uid, out var xform))
        {
            var parent = xform.ParentUid;
            while (parent.IsValid())
            {
                if (roots.Contains(parent))
                {
                    children.Add(uid);
                    break;
                }

                parent = Transform(parent).ParentUid;
            }
        }

        return children;
    }

    private bool SafeLabTree(HashSet<EntityUid> roots, HashSet<EntityUid> allowed)
    {
        var minds = EntityManager.System<MindSystem>();
        foreach (var child in LabChildren(roots))
        {
            if (!allowed.Contains(child) || HasComp<ActorComponent>(child) || minds.TryGetMind(child, out _, out _))
                return false;
        }

        foreach (var entity in roots)
        {
            if (!TerminatingOrDeleted(entity) &&
                (HasComp<ActorComponent>(entity) || minds.TryGetMind(entity, out _, out _)))
                return false;
        }

        return true;
    }

    // Closing a record also queues its unfinished paperwork for deletion.
    private bool SafeLabIssues(PrisonTestInmate inmate, CorrectionalLaborLedgerComponent ledger, bool includeItems)
    {
        var roots = includeItems ? new HashSet<EntityUid>(inmate.Items) : new HashSet<EntityUid>();
        if (ledger.Orders.TryGetValue(inmate.Key.Id, out var order))
        {
            if (order.Account.LabItems != inmate.Items || order.Dna != inmate.Dna)
                return false;

            foreach (var (request, receipt) in order.Pairs)
            {
                roots.Add(request);
                roots.Add(receipt);
            }
        }

        return SafeLabTree(roots, new HashSet<EntityUid>());
    }

    private void RemoveLabItems(HashSet<EntityUid> items)
    {
        foreach (var uid in items)
        {
            if (!TerminatingOrDeleted(uid))
                QueueDel(uid);
        }

        items.Clear();
    }

    private bool CleanupLab(EntityUid controller, PrisonTestComponent lab, CorrectionalLaborLedgerComponent ledger)
    {
        if (!SafeLabTree(lab.Roots, lab.InitialChildren))
            return false;

        foreach (var inmate in lab.Inmates)
        {
            if (!OwnsTestRecord(inmate, ledger) || !SafeLabIssues(inmate, ledger, true))
                return false;
        }

        foreach (var inmate in lab.Inmates)
        {
            if (!_records.RemoveRecord(inmate.Key))
                return false;

            ledger.Accounts.Remove(inmate.Dna);
            RemoveLabItems(inmate.Items);
        }

        RemoveLabItems(lab.Roots);
        QueueDel(controller);
        return true;
    }
}
