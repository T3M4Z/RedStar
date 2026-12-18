using Content.Shared.Access.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private MobStateSystem _mobState = default!;

    private bool StaffPresent(EntityUid actor, EntityUid worker, bool security)
    {
        if (!actor.IsValid() || actor == worker || TerminatingOrDeleted(actor) ||
            EntityManager.IsQueuedForDeletion(actor) || _mobState.IsIncapacitated(actor) ||
            _station.GetOwningStation(actor) != _station.GetOwningStation(worker) ||
            !_interaction.InRangeUnobstructed(actor, worker) ||
            TryGetDetaineeRecord(actor, actor, out _))
            return false;

        var tags = _access.FindAccessTags(actor);
        return security ? tags.Contains("Brig") : tags.Contains("Janitor");
    }

    private void AddStaffVerbs(EntityUid actor, EntityUid worker, CorrectionalLaborOrder order,
        Action<string, Action> add)
    {
        var account = order.Account;
        void Staff(string label, bool security, Action action)
        {
            if (!StaffPresent(actor, worker, security))
                return;

            add(label, () =>
            {
                if (StaffPresent(actor, worker, security))
                    action();
            });
        }

        if (!account.Filed || account.EscortDelivered || account.Trust == 0)
            return;

        if (!order.Sponsor.IsValid())
        {
            Staff("rs-labor-contract", false, () =>
            {
                order.Sponsor = actor;
                order.Revision++;
                _popup.PopupEntity(Loc.GetString("rs-labor-invite"), worker, worker);
            });
        }
        else if (order.Accepted && order.Sponsor != actor && !order.Escort.IsValid())
        {
            Staff("rs-labor-escort", true, () =>
            {
                order.Escort = actor;
                order.Revision++;
                _popup.PopupEntity(Loc.GetString("rs-labor-trip"), worker, worker);
            });
        }
    }

    private void AddContract(EntityUid worker, CorrectionalLaborOrder order, Action<string, Action> add)
    {
        var account = order.Account;
        if (order.ContractCompleted && account.Trust == 2 && !order.ReviewRequested)
        {
            add("rs-labor-request", () =>
            {
                order.ReviewRequested = true;
                order.Revision++;
                _popup.PopupEntity(Loc.GetString("rs-labor-pending"), worker, worker);
            });
        }

        if (!order.Sponsor.IsValid())
            return;

        add("rs-labor-cancel", () =>
        {
            order.CancelContract();
            order.Revision++;
            _popup.PopupEntity(Loc.GetString("rs-labor-cancelled"), worker, worker);
        });

        if (!order.Accepted)
        {
            add("rs-labor-accept", () =>
            {
                if (!StaffPresent(order.Sponsor, worker, false))
                {
                    _popup.PopupEntity(Loc.GetString("rs-labor-absent"), worker, worker);
                    return;
                }

                order.Accepted = true;
                order.Revision++;
                _popup.PopupEntity(Loc.GetString("rs-labor-await"), worker, worker);
            });
        }
    }

    private void Deliver(EntityUid device, EntityUid worker, CorrectionalLaborOrder order,
        (EntityUid? Bag, EntityUid? Wrapper) materials)
    {
        if (!order.Accepted || !StaffPresent(order.Sponsor, worker, false) ||
            !StaffPresent(order.Escort, worker, true))
        {
            _popup.PopupEntity(Loc.GetString("rs-labor-absent"), worker, worker);
            return;
        }

        Recycle(device, worker, order, true, materials);
    }
}
