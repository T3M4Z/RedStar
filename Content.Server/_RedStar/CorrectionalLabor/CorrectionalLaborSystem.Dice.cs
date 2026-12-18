using Content.Shared.Dice;
using Content.Shared.Verbs;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    private void AddDieVerb(EntityUid die, DiceComponent component, GetVerbsEvent<InteractionVerb> args)
    {
        var user = args.User;
        if (!args.CanAccess || !args.CanInteract || !args.CanComplexInteract ||
            MetaData(die).EntityPrototype?.ID != "d6Dice" || !CanSubmit(user, die) ||
            !TryGetDetaineeRecord(user, user, out var key) ||
            !TryComp<CorrectionalLaborLedgerComponent>(key.OriginStation, out var ledger) ||
            !ledger.Orders.TryGetValue(key.Id, out var order) || !MatchesWorker(user, order) || order.Account.Filed && order.Worker != user)
            return;

        var account = order.Account;
        if (account.Trust == 0 || account.LoadedDie.IsValid() && !TerminatingOrDeleted(account.LoadedDie))
            return;

        var revision = order.Revision;
        args.Verbs.Add(new InteractionVerb
        {
            Text = Loc.GetString("rs-labor-cheat"),
            Act = () =>
            {
                if (order.Revision != revision || !CanSubmit(user, die) ||
                    !TryGetDetaineeRecord(user, user, out var current) || !current.Equals(key) ||
                    !ledger.Orders.TryGetValue(key.Id, out var active) || active != order ||
                    !MatchesWorker(user, order) || order.Account.Filed && order.Worker != user)
                    return;

                order.Revision++;
                QueueDel(die);
                account.LoadedDie = SpawnAtPosition("d6DiceTricked", Transform(user).Coordinates);
                account.LabItems?.Add(account.LoadedDie);
                _popup.PopupEntity(Loc.GetString("rs-labor-hidden"), user, user);
            },
        });
    }

    private void AddEvidence(EntityUid actor, EntityUid station, PrisonSession session,
        CorrectionalLaborOrder order, string name)
    {
        var account = order.Account;
        var die = account.LoadedDie;
        if (account.Cheated || !die.IsValid() || !CanSubmit(actor, die) ||
            MetaData(die).EntityPrototype?.ID != "d6DiceTricked")
            return;

        // Only the exact die issued on this station implicates its maker, never the current holder.
        AddChoice(session, order, "rs-labor-confirm", () =>
        {
            if (_station.GetOwningStation(actor) != station || !CanSubmit(actor, die))
                return;

            account.Cheated = true;
            order.ReviewRequested = false;
            order.CancelContract();
            order.Revision++;
            QueueDel(die);
            if (order.Worker.IsValid() && !TerminatingOrDeleted(order.Worker))
                _popup.PopupEntity(Loc.GetString("rs-labor-caught"), order.Worker, order.Worker);
        }, prefix: name + " · ");
    }
}
