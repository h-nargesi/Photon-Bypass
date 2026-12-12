using PhotonBypass.Tools;

namespace PhotonBypass.Test.Facts.BasicFunctions.Shared;

public class PersianHandlerTest
{
    [Fact]
    public void ToPersianString_ShouldReturnTwoDigitStringString()
    {
        var result = DateTime.Parse("2025-05-28").ToPersianString();

        Assert.Equal("1404/03/07", result);
    }

    [Fact]
    public void ToPersianDayOfMonth_ShouldReturnTwoDigitStringString_WithFormat()
    {
        var result = DateTime.Parse("2025-05-28").ToPersianDayOfMonth();

        Assert.Equal("07", result);
    }

    [Fact]
    public void ToPersianDayLabel_ShouldReturnTheMonthNameOnTheFirst()
    {
        Assert.Equal("فروردین", DateTime.Parse("2025-03-21").ToPersianDayLabel());
        Assert.Equal("اسفند", DateTime.Parse("2025-02-19").ToPersianDayLabel());
    }

    [Fact]
    public void ToPersianDayLabel_ShouldKeepTheDayNumberOffTheFirst()
    {
        Assert.Equal("07", DateTime.Parse("2025-05-28").ToPersianDayLabel());
    }

    [Fact]
    public void ToPersianDayMonth_ShouldReturnDayAndMonthNameWithoutYear()
    {
        Assert.Equal("01 فروردین", DateTime.Parse("2025-03-21").ToPersianDayMonth());
        Assert.Equal("07 خرداد", DateTime.Parse("2025-05-28").ToPersianDayMonth());
    }

    [Fact]
    public void MonthToDays_ShouldAddMouthAndReturnDays()
    {
        var result = DateTime.Parse("2025-05-28").AddPersianMonthToDays(2);

        Assert.Equal(62, result);
    }
}
