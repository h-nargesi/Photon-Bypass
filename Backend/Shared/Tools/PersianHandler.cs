using System.Globalization;

namespace PhotonBypass.Tools;

public static class PersianHandler
{
    /// <summary>The 12 Shamsi month names in order — PersianCalendar gives no month names and the
    /// fa-IR culture's month names are the Gregorian ones.</summary>
    private static readonly string[] PersianMonthNames =
    [
        "فروردین", "اردیبهشت", "خرداد", "تیر", "مرداد", "شهریور",
        "مهر", "آبان", "آذر", "دی", "بهمن", "اسفند",
    ];

    public static string ToPersianString(this DateTime date)
    {
        var cl = new PersianCalendar();
        return $"{cl.GetYear(date):D4}/{cl.GetMonth(date):D2}/{cl.GetDayOfMonth(date):D2}";
    }

    public static string ToPersianDayOfMonth(this DateTime date)
    {
        return new PersianCalendar().GetDayOfMonth(date).ToString("D2");
    }

    /// <summary>Chart x-axis label: the Shamsi month name on the 1st of the month, the day number otherwise.</summary>
    public static string ToPersianDayLabel(this DateTime date)
    {
        var cl = new PersianCalendar();
        var day = cl.GetDayOfMonth(date);
        return day == 1
            ? PersianMonthNames[cl.GetMonth(date) - 1]
            : day.ToString("D2");
    }

    /// <summary>Full day title without the year, e.g. «07 آذر» — the tooltip of the traffic chart.</summary>
    public static string ToPersianDayMonth(this DateTime date)
    {
        var cl = new PersianCalendar();
        return $"{cl.GetDayOfMonth(date):D2} {PersianMonthNames[cl.GetMonth(date) - 1]}";
    }

    public static int AddPersianMonthToDays(this DateTime date, int month)
    {
        return (int)(date.AddPersianMonth(month) - date).TotalDays;
    }

    private static DateTime AddPersianMonth(this DateTime date, int month)
    {
        return new PersianCalendar().AddMonths(date, month);
    }
}
