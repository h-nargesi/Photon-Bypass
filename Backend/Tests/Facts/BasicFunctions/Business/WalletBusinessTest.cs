using FluentAssertions;
using PhotonBypass.Domain.Account.Business;
using PhotonBypass.Domain.Account.Entity;

namespace PhotonBypass.Test.Facts.BasicFunctions.Business;

public class WalletBusinessTest
{
    [Theory]
        // Docs/28: every user pays the difference — the retired OldUser bit
        // never skipped payment, and the ladder keeps it that way
        [InlineData(-5, 10, 15, true)]
        [InlineData(5, 10, 5, true)]
    // balance at or above the estimate never needs money
    [InlineData(15, 10, 0, false)]
    // zero/zero is a no-op
    [InlineData(0, 0, 0, false)]
    public void CheckMoneyNeed_Theory(int balance, int estimate, int expected_need, bool expected)
    {
        var account = new PanelUserEntity();

        var result = account.CheckMoneyNeed(balance, estimate, out var money_need);

        result.Should().Be(expected);
        money_need.Should().Be(expected_need);
    }
}
