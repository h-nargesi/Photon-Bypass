using FluentAssertions;
using PhotonBypass.Portal.Requests;

namespace PhotonBypass.Test.Facts.BasicFunctions.Portal;

public class HistoryRequestTest
{
    [Fact]
    public void EmptyFilters_YieldNullDates()
    {
        var request = new HistoryRequest();

        request.From.Should().BeNull();
        request.To.Should().BeNull();
        request.FromDateTime.Should().BeNull();
        request.ToDateTime.Should().BeNull();
    }

    [Fact]
    public void UnixMillisecondEpoch_ConvertsToLocalDateTime()
    {
        var local = new DateTime(2026, 10, 13, 15, 30, 0, DateTimeKind.Local);
        var epoch = new DateTimeOffset(local).ToUnixTimeMilliseconds();

        var request = new HistoryRequest { From = epoch };

        request.FromDateTime.Should().Be(local);
    }

    [Fact]
    public void UnixMillisecondEpoch_To_ConvertsToLocalDateTime()
    {
        var local = new DateTime(2026, 10, 13, 23, 59, 59, 999, DateTimeKind.Local);
        var epoch = new DateTimeOffset(local).ToUnixTimeMilliseconds();

        var request = new HistoryRequest { To = epoch };

        request.ToDateTime.Should().Be(local);
    }
}
