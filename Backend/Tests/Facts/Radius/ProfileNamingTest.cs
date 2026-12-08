using FluentAssertions;
using PhotonBypass.Mikrotik.Radius.Application;

namespace PhotonBypass.Test.Facts.Radius;

/// <summary>
/// The deterministic User Manager names (Docs/37 D3, Docs/39 D4):
/// gigabyte labels, burst before the base, and an -as/-fa twin because
/// starts-when lives on the profile row.
/// </summary>
public class ProfileNamingTest
{
    [Fact]
    public void AssignedProfile_KeepsTheDocs37Scheme()
    {
        UserManagerHelper.ProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: false)
            .Should().Be("profile-tr25G-ex30d-sp16M8M-as");
    }

    [Fact]
    public void FirstAuthProfile_AppendsTheFaSuffix()
    {
        UserManagerHelper.ProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: true)
            .Should().Be("profile-tr25G-ex30d-sp16M8M-fa");
    }

    [Fact]
    public void FirstAuthProfile_NeverCollidesWithItsAssignedTwin()
    {
        var assigned = UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: false);
        var first_auth = UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: true);

        assigned.Should().Be("profile-ex10d-as");
        first_auth.Should().Be("profile-ex10d-fa");
        first_auth.Should().NotBe(assigned);
    }

    [Theory]
    // every axis combination still resolves deterministically
    [InlineData(null, null, null, null, false, "profile-as")]
    [InlineData(null, null, null, null, true, "profile-fa")]
    [InlineData(90, null, 4, null, true, "profile-ex90d-sp4M-fa")]
    [InlineData(null, 5368709120, null, null, true, "profile-tr5G-fa")]
    public void ProfileNameOf_EveryCombination(int? days, long? traffic, int? rate, int? burst, bool first_auth, string expected)
    {
        UserManagerHelper.ProfileNameOf(days, traffic, rate, burst, first_auth).Should().Be(expected);
    }

    [Fact]
    public void RateLimitationName_KeepsTheBaseWhenThereIsNoBurst()
    {
        UserManagerHelper.RateLimitationName(16, null).Should().Be("limit-speed-16Mb");
        UserManagerHelper.RateLimitationName(4, 8).Should().Be("limit-speed-8Mb-4Mb");
        UserManagerHelper.RateLimitationName(4, null).Should().NotBe(UserManagerHelper.RateLimitationName(16, null));
    }

    [Fact]
    public void TrafficLimitationName_UsesWholeGigabytes()
    {
        UserManagerHelper.TrafficLimitationName(40 * 1073741824L).Should().Be("limit-traffic-40GB");
    }
}
