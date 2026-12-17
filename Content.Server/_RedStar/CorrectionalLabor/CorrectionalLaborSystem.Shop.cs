using Robust.Shared.Prototypes;

namespace Content.Server._RedStar.CorrectionalLabor;

public sealed partial class CorrectionalLaborSystem
{
    private void ShowBalance(EntityUid user, PrisonAccount account)
    {
        _popup.PopupEntity(Loc.GetString("rs-labor-summary",
            ("balance", account.Balance), ("trust", account.Trust)), user, user);
    }

    private void AddShop(EntityUid device, EntityUid user, CorrectionalLaborOrder order, PrisonSession session)
    {
        var account = order.Account;
        void Offer(string label, EntProtoId product, int cost, bool privilege = false, EntProtoId? extra = null)
        {
            var reason = privilege && account.Trust == 0 ? "rs-labor-locked" :
                account.Balance < cost ? "rs-labor-poor" : null;

            void Vend()
            {
                account.Balance -= cost;
                order.Revision++;
                var item = SpawnAtPosition(product, Transform(device).Coordinates);
                account.LabItems?.Add(item);
                if (extra is { } second)
                {
                    var accessory = SpawnAtPosition(second, Transform(device).Coordinates);
                    account.LabItems?.Add(accessory);
                }

                ShowBalance(user, account);
            }

            AddChoice(session, order, label, reason == null ? Vend : null, product.ToString(),
                suffix: reason == null ? "" : " · " + Loc.GetString(reason));
        }

        Offer("rs-labor-chips", "FoodSnackChips", 1);
        Offer("rs-labor-chocolate", "FoodSnackChocolate", 1);
        Offer("rs-labor-raisins", "FoodSnackRaisins", 1);
        Offer("rs-labor-ramen", "RS14PrisonRamen", 2);
        Offer("rs-labor-letter", "Paper", 1, true, "Pen");
        Offer("rs-labor-die", "d6Dice", 2, true);
    }
}
