using FluentAssertions;
using PhotonBypass.Mikrotik.Radius.Application;

namespace PhotonBypass.Test.Facts.Radius;

/// <summary>
/// The deterministic User Manager names (Docs/37 D3, Docs/39 D4, Docs/50 D6):
/// the connection segment first, gigabyte labels, burst before the base, and an
/// -as/-fa twin because starts-when lives on the profile row.
/// </summary>
public class ProfileNamingTest
{
    [Fact]
    public void AssignedProfile_KeepsTheDocs37Scheme_BehindTheConnectionSegment()
    {
        UserManagerHelper.ProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: false, connections: 3)
            .Should().Be("profile-u3-tr25G-ex30d-sp16M8M-as");
    }

    [Fact]
    public void FirstAuthProfile_AppendsTheFaSuffix()
    {
        UserManagerHelper.ProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: true, connections: 3)
            .Should().Be("profile-u3-tr25G-ex30d-sp16M8M-fa");
    }

    [Fact]
    public void FirstAuthProfile_NeverCollidesWithItsAssignedTwin()
    {
        var assigned = UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: false, connections: 1);
        var first_auth = UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: true, connections: 1);

        assigned.Should().Be("profile-u1-ex10d-as");
        first_auth.Should().Be("profile-u1-ex10d-fa");
        first_auth.Should().NotBe(assigned);
    }

    // D6: two grants that differ only in the connection count never share a profile row
    [Fact]
    public void ConnectionCount_SeparatesOtherwiseEqualProfiles_AndNullIsUnlimited()
    {
        UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: false, connections: 1)
            .Should().NotBe(UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: false, connections: 2));
        UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: false, connections: null)
            .Should().Be("profile-u0-ex10d-as");

        UserManagerHelper.OverrideSharedUsersOf(2).Should().Be("2");
        UserManagerHelper.OverrideSharedUsersOf(null).Should().Be(UserManagerHelper.UnlimitedSharedUsers);
    }

    // the read-back fallback for a grant assigned before the -u{n} segment
    [Fact]
    public void LegacyProfileName_IsThePreD6Name()
    {
        UserManagerHelper.LegacyProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: true)
            .Should().Be("profile-tr25G-ex30d-sp16M8M-fa");
        UserManagerHelper.LegacyProfileNameOf(null, null, null, null, first_auth: false)
            .Should().Be("profile-as");
    }

    [Theory]
    // every axis combination still resolves deterministically
    [InlineData(null, null, null, null, false, "profile-u1-as")]
    [InlineData(null, null, null, null, true, "profile-u1-fa")]
    [InlineData(90, null, 4, null, true, "profile-u1-ex90d-sp4M-fa")]
    [InlineData(null, 5368709120, null, null, true, "profile-u1-tr5G-fa")]
    public void ProfileNameOf_EveryCombination(int? days, long? traffic, int? rate, int? burst, bool first_auth, string expected)
    {
        UserManagerHelper.ProfileNameOf(days, traffic, rate, burst, first_auth, connections: 1).Should().Be(expected);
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
