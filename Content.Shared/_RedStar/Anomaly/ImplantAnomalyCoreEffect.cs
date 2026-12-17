// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Trauma.Surgery.Graph;
using Content.Shared.Body;
using Robust.Shared.Prototypes;

namespace Content.Shared._RedStar.Anomaly;

[ByRefEvent]
public record struct ImplantAnomalyCoreEvent(EntityUid Patient, EntityUid Head, EntityUid Surgeon, bool Success = false);

[Serializable]
public sealed partial class ImplantAnomalyCoreEffect : SurgeryStepEffect
{
    public override bool Apply(EntityUid target, EntityUid? surgeon, EntityUid? usedItem,
        ProtoId<OrganCategoryPrototype>? organ, IEntityManager entityManager)
    {
        if (usedItem is not { } core || surgeon is not { } doctor)
            return false;

        var ev = new ImplantAnomalyCoreEvent(GetPatient(target, entityManager), target, doctor);
        entityManager.EventBus.RaiseLocalEvent(core, ref ev);
        return ev.Success;
    }
}
