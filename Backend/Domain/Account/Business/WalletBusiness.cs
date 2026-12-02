using PhotonBypass.Domain.Account.Entity;

namespace PhotonBypass.Domain.Account.Business;

public static class WalletBusiness
{
    public static bool CheckMoneyNeed(this PanelUserEntity account, int balance, int estimate, out int money_need)
    {
        // Docs/28: OldUser no longer skips payment. A purchase finishes only
        // when the balance covers the whole price. The group threshold is a
        // separate floor, applied by the caller.
        if (balance < estimate)
        {
            money_need = estimate - balance;
            return true;
        }

        money_need = 0;
        return false;
    }
}