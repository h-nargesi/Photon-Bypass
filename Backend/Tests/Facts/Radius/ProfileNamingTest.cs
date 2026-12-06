using FluentAssertions;
using PhotonBypass.Mikrotik.Radius.Application;

namespace PhotonBypass.Test.Facts.Radius;

/// <summary>
/// The deterministic User Manager profile names (Docs/37 D1/D3, Docs/39 D4):
/// the -fa twin is its own row because starts-when lives on the profile.
/// </summary>
public class ProfileNamingTest
{
    [Fact]
    public void AssignedProfile_KeepsTheDocs37Scheme()
    {
        UserManagerHelper.ProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: false)
            .Should().Be($"profile-{25 * 1073741824L}B-30d-8M-16M");
    }

    [Fact]
    public void FirstAuthProfile_AppendsTheFaSuffix()
    {
        UserManagerHelper.ProfileNameOf(30, 25 * 1073741824L, 8, 16, first_auth: true)
            .Should().Be($"profile-{25 * 1073741824L}B-30d-8M-16M-fa");
    }

    [Fact]
    public void FirstAuthProfile_NeverCollidesWithItsAssignedTwin()
    {
        var assigned = UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: false);
        var first_auth = UserManagerHelper.ProfileNameOf(10, null, null, null, first_auth: true);

        assigned.Should().Be("profile-10d");
        first_auth.Should().Be("profile-10d-fa");
        first_auth.Should().NotBe(assigned);
    }

    [Theory]
    // every axis combination still resolves deterministically
    [InlineData(null, null, null, null, false, "profile")]
    [InlineData(null, null, null, null, true, "profile-fa")]
    [InlineData(90, null, 4, null, true, "profile-90d-4M-fa")]
    [InlineData(null, 5368709120, null, null, true, "profile-5368709120B-fa")]
    public void ProfileNameOf_EveryCombination(int? days, long? traffic, int? rate, int? burst, bool first_auth, string expected)
    {
        UserManagerHelper.ProfileNameOf(days, traffic, rate, burst, first_auth).Should().Be(expected);
    }
}
