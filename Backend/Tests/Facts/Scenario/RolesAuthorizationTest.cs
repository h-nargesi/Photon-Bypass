using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using PhotonBypass.Domain.Account.Model;
using PhotonBypass.Portal;
using PhotonBypass.Portal.Basical;
using PhotonBypass.Portal.Requests;
using PhotonBypass.Test.Initializer;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;

namespace PhotonBypass.Test.Facts.Scenario;

/// <summary>
/// Roles wiring (Docs/20 phase 1, Docs/40): the ladder value as the role
/// claim in the JWT, type/derived flags in get-user, and Manager/Admin
/// policy enforcement on a validated principal.
/// </summary>
public class RolesAuthorizationTest(ProgramLevelInitializer.Factory factory) : HttpHandler(factory)
{
    [Fact]
    public async Task Login_AdminTokenCarriesAdminRoleClaim_RegisteredUserCarriesAccountCreatorClaim()
    {
        var admin_token = await LoginAndGetToken("admin", "admin");
        Assert.Equal(nameof(PanelUserType.Admin), RoleClaimOf(admin_token));

        await Register("roles_user01", "90", "Passw0rd1");

        // Docs/40 D6: registration creates an AccountCreator
        var user_token = await LoginAndGetToken("roles_user01", "Passw0rd1");
        Assert.Equal(nameof(PanelUserType.AccountCreator), RoleClaimOf(user_token));
    }

    [Fact]
    public async Task GetUser_ReportsTypeAndDerivedFlags()
    {
        // admin: Type=4 comes from the scenario seed (Tests/Data/Sql/DbScenario/init.sql)
        await Login("admin", "admin");
        var admin = await GetUser();
        Assert.Equal("4", admin["type"]);
        Assert.Equal("True", admin["isAdmin"]);
        Assert.Equal("True", admin["canRenew"]);
        Assert.Equal("True", admin["canCreateAccount"]);

        // registered user: an AccountCreator with the customer capabilities
        await Register("roles_user02", "91", "Passw0rd1");
        await Login("roles_user02", "Passw0rd1");
        var user = await GetUser();
        Assert.Equal("2", user["type"]);
        Assert.Equal("False", user["isManager"]);
        Assert.Equal("True", user["canRenew"]);
        Assert.Equal("True", user["canCreateAccount"]);
    }

    [Fact]
    public async Task Policies_EnforceRoleMatrixOnValidatedPrincipals()
    {
        using var scope = ServiceProvider.CreateScope();
        var authorization = scope.ServiceProvider.GetRequiredService<IAuthorizationService>();

        await Register("roles_user03", "92", "Passw0rd1");
        var user_token = await LoginAndGetToken("roles_user03", "Passw0rd1");
        var admin_token = await LoginAndGetToken("admin", "admin");

        var user_principal = ValidateToken(user_token);
        var admin_principal = ValidateToken(admin_token);

        // admin passes both (Manager policy includes Admin, Docs/20 D10)
        (await authorization.AuthorizeAsync(admin_principal, null, ServiceFactory.AdminPolicy))
            .Succeeded.Should().BeTrue();
        (await authorization.AuthorizeAsync(admin_principal, null, ServiceFactory.ManagerPolicy))
            .Succeeded.Should().BeTrue();

        // a plain user passes neither
        (await authorization.AuthorizeAsync(user_principal, null, ServiceFactory.AdminPolicy))
            .Succeeded.Should().BeFalse();
        (await authorization.AuthorizeAsync(user_principal, null, ServiceFactory.ManagerPolicy))
            .Succeeded.Should().BeFalse();

        // a synthetic manager principal (scenario managers are seeded by the
        // phase-4 tests) passes Manager only
        var manager_principal = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.Role, nameof(PanelUserType.Manager))], "Bearer"));
        (await authorization.AuthorizeAsync(manager_principal, null, ServiceFactory.ManagerPolicy))
            .Succeeded.Should().BeTrue();
        (await authorization.AuthorizeAsync(manager_principal, null, ServiceFactory.AdminPolicy))
            .Succeeded.Should().BeFalse();
    }

    private async Task<string> LoginAndGetToken(string username, string password)
    {
        var response = await Client.PostAsJsonAsync("/api/auth/token", new TokenRequest
        {
            Username = username,
            Password = password,
        });
        var data = await CheckResponseObject(response);
        return data["access_token"] ?? throw new Exception("access_token missing");
    }

    private static string RoleClaimOf(string token)
    {
        // serialized either as the short "role" name or the long ClaimTypes.Role
        // URI depending on the handler's claim-type map; both are valid JWTs
        return new JwtSecurityTokenHandler().ReadJwtToken(token).Claims
            .FirstOrDefault(claim => claim.Type is "role" or ClaimTypes.Role)?.Value
            ?? throw new Exception("role claim missing from token");
    }

    /// <summary>
    /// Same handler + parameters the JwtBearer middleware uses, so the inbound
    /// "role" → ClaimTypes.Role mapping is exercised for real.
    /// </summary>
    private static ClaimsPrincipal ValidateToken(string token)
    {
        return new JwtSecurityTokenHandler().ValidateToken(token, new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = IdentityHelper.Issuer,
            ValidateAudience = true,
            ValidAudience = IdentityHelper.Issuer,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = IdentityHelper.Key,
            ClockSkew = TimeSpan.Zero,
        }, out _);
    }
}
