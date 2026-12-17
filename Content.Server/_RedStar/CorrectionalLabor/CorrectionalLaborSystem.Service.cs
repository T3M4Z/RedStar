using Content.Shared.Access.Systems;
using Content.Shared.Interaction;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;

    private bool StaffPresent(EntityUid actor, EntityUid worker, bool security)
    {
        if (!actor.IsValid() || actor == worker || TerminatingOrDeleted(actor) ||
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

        Staff("rs-labor-inspect", true, () =>
        {
            var status = account.Cheated ? "rs-labor-violation" :
                order.ReviewRequested ? "rs-labor-review" : "rs-labor-standing";
            _popup.PopupEntity(Loc.GetString(status, ("trust", account.Trust)), worker, actor);
        });

        if (account.Recycled || account.Trust == 0)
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
        if (account.ContractCompleted && account.Trust == 2 && !order.ReviewRequested)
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
        else if (order.Escort.IsValid())
        {
            // The worker chooses when to hand over their items. Neither staff member can confiscate them.
            add("rs-labor-deliver", () =>
            {
                if (!StaffPresent(order.Sponsor, worker, false) || !StaffPresent(order.Escort, worker, true))
                {
                    _popup.PopupEntity(Loc.GetString("rs-labor-absent"), worker, worker);
                    return;
                }

                Recycle(worker, order, true);
            });
        }
    }
}
