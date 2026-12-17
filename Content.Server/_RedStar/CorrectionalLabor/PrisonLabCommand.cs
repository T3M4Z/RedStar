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
    public readonly List<PrisonTestInmate> Inmates = new();
    public int Selected;
    public EntityUid Guard;
    public EntityUid Janitor;
}

public sealed record PrisonTestInmate(EntityUid Body, StationRecordKey Key, string Dna);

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
        while (labs.MoveNext(out _, out var current))
        {
            if (current.OwnerId == owner)
            {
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
        if (!_records.TryGetRecord<GeneralStationRecord>(inmate.Key, out var record) || record.DNA != inmate.Dna ||
            !TryComp<CorrectionalLaborLedgerComponent>(station, out var ledger))
            return false;

        switch (args[0])
        {
            case "status" when args.Length == 1:
                if (!ledger.Accounts.TryGetValue(inmate.Dna, out var account))
                    return false;

                var summary = inmate.Dna + "\n" + Loc.GetString("rs-labor-summary", ("balance", account.Balance), ("trust", account.Trust));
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
                return _security.TryChangeStatus(inmate.Key, SecurityStatus.Discharged, null);
            case "detain":
                return _security.TryChangeStatus(inmate.Key, SecurityStatus.Detained, null);
            case "reset":
                _security.TryChangeStatus(inmate.Key, SecurityStatus.Discharged, null);
                ledger.Accounts.Remove(inmate.Dna);
                return _security.TryChangeStatus(inmate.Key, SecurityStatus.Detained, null);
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
                (2, 0) => "RS14CorrectionalLaborStation",
                (1, -2) => "RS14PrisonStaff",
                _ => "Grille",
            };
            SpawnAtPosition(prototype, At(x, y));
        }

        SpawnAtPosition("DrinkWaterBottleFull", At(-1, 0));
        SpawnAtPosition("RS14PrisonRamen", At(-1, 0));
        SpawnAtPosition("FoodPacketChipsTrash", At(1, 1));
        SpawnAtPosition("FoodPacketChocolateTrash", At(1, 1));
        var lab = EnsureComp<PrisonTestComponent>(SpawnAtPosition(null, center));
        lab.OwnerId = owner;
        lab.Original = body;
        if (mode is "full" or "legacy")
        {
            lab.Janitor = SpawnAtPosition("MobHuman", At(-1, -1));
            lab.Guard = SpawnAtPosition("MobHuman", At(1, -1));
            EnsureComp<AccessComponent>(lab.Janitor);
            EnsureComp<AccessComponent>(lab.Guard);
            _tags.TrySetTags(lab.Janitor, ["Janitor"]);
            _tags.TrySetTags(lab.Guard, ["Brig"]);
        }

        for (var i = 0; i < (mode is "single" or "legacy" ? 1 : 2); i++)
        {
            var worker = SpawnAtPosition("MobHuman", At(i, 1));
            var id = "PrisonTest-" + GetNetEntity(worker);
            var dna = EnsureComp<DnaComponent>(worker);
            dna.DNA = id;
            Dirty(worker, dna);
            var key = _records.AddRecordEntry<GeneralStationRecord>(station,
                new GeneralStationRecord { Name = id, DNA = id, JobPrototype = "Passenger" });
            _records.AddRecordEntry(key, new CriminalRecord());
            lab.Inmates.Add(new PrisonTestInmate(worker, key, id));
            if (!_security.TryChangeStatus(key, SecurityStatus.Detained, null))
                return false;
        }

        return true;
    }
}
