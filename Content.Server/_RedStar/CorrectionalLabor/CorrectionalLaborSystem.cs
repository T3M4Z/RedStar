using Content.Server.Station.Systems;
using Content.Shared.CriminalRecords;
using Content.Shared.Forensics.Components;
using Content.Shared.Security;
using Content.Shared.StationRecords;
using Content.Shared.StationRecords.Systems;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem : EntitySystem
{
    [Dependency] private ServerStationSystem _station = default!;
    [Dependency] private StationRecordsSystem _records = default!;

    /// <summary>
    /// Resolve the participant at the work site without requiring a confiscated ID.
    /// Call on acceptance and again on completion, comparing the original key and actor.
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
