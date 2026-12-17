using Robust.Shared.Prototypes;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    private void ShowBalance(EntityUid user, PrisonAccount account)
    {
        _popup.PopupEntity(Loc.GetString("rs-labor-summary",
            ("balance", account.Balance), ("trust", account.Trust)), user, user);
    }

    private void AddShop(EntityUid user, CorrectionalLaborOrder order, Action<string, Action> add)
    {
        var account = order.Account;
        void Offer(string label, EntProtoId product, int cost, bool privilege = false, EntProtoId? extra = null)
        {
            if (account.Balance < cost || privilege && account.Trust == 0)
                return;

            add(label, () =>
            {
                if (account.Balance < cost || privilege && account.Trust == 0)
                    return;

                account.Balance -= cost;
                order.Revision++;
                SpawnAtPosition(product, Transform(user).Coordinates);
                if (extra is { } second)
                    SpawnAtPosition(second, Transform(user).Coordinates);

                ShowBalance(user, account);
            });
        }

        Offer("rs-labor-chips", "FoodSnackChips", 1);
        Offer("rs-labor-chocolate", "FoodSnackChocolate", 1);
        Offer("rs-labor-raisins", "FoodSnackRaisins", 1);
        Offer("rs-labor-ramen", "DrinkRamen", 2);
        Offer("rs-labor-letter", "Paper", 1, true, "Pen");
        Offer("rs-labor-die", "d6Dice", 2, true);

        if (account.Trust == 0)
            return;

        foreach (var item in _hands.EnumerateHeld(user))
        {
            if (MetaData(item).EntityPrototype?.ID != "d6Dice" || !CanSubmit(user, item))
                continue;

            add("rs-labor-cheat", () =>
            {
                if (account.Trust == 0 || !CanSubmit(user, item))
                    return;

                account.Cheated = true;
                order.ReviewRequested = false;
                order.CancelContract();
                order.Revision++;
                QueueDel(item);
                SpawnAtPosition("d6DiceTricked", Transform(user).Coordinates);
                _popup.PopupEntity(Loc.GetString("rs-labor-caught"), user, user);
            });
            break;
        }
    }
}
