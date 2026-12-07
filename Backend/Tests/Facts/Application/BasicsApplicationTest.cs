using FluentAssertions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Moq;
using PhotonBypass.Application.Basics;
using PhotonBypass.Application.Management.Model;
using PhotonBypass.Domain.Static;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Mock.MockLocalRepository;

namespace PhotonBypass.Test.Facts.Application;

public class BasicsApplicationTest : UnitLevelServiceInitializer
{
    protected override void AddClassTestServices(IHostApplicationBuilder builder)
    {
        // the default PriceRepositoryMoq is transient, so a setup made on the
        // instance resolved by the test would not be visible to BasicsApplication;
        // re-registering it as scoped makes both share one mock per scope
        builder.Services.AddScoped<PriceRepositoryMoq>();
    }

    [Fact]
    public async Task GetPrices_MapsVisiblePrices_WithSplitDescriptionLines()
    {
        using var scope = App.Services.CreateScope();
        var basics = scope.ServiceProvider.GetRequiredService<IBasicsApplication>();
        var price_moq = scope.ServiceProvider.GetRequiredService<PriceRepositoryMoq>();

        price_moq.Setup(repo => repo.GetVisibles()).ReturnsAsync(
        [
            new PriceEntity
            {
                Title = "Plan A",
                Caption = "Best value",
                Description = "line one\nline two",
            },
            new PriceEntity
            {
                Title = "Plan B",
                Caption = "Cheap",
                Description = "single line",
            },
        ]);

        var result = await basics.GetPrices();

        result.Code.Should().Be(200);
        result.Data.Should().HaveCount(2);

        var first = result.Data![0];
        first.Title.Should().Be("Plan A");
        first.Caption.Should().Be("Best value");
        first.Description.Should().Equal("line one", "line two");

        result.Data![1].Description.Should().ContainSingle().Which.Should().Be("single line");
    }

    [Fact]
    public async Task GetPrices_WithoutVisiblePrices_ReturnsEmptyList()
    {
        using var scope = App.Services.CreateScope();
        var basics = scope.ServiceProvider.GetRequiredService<IBasicsApplication>();
        var price_moq = scope.ServiceProvider.GetRequiredService<PriceRepositoryMoq>();

        price_moq.Setup(repo => repo.GetVisibles()).ReturnsAsync([]);

        var result = await basics.GetPrices();

        result.Code.Should().Be(200);
        result.Data.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task GetAppConfig_MirrorsTheManagementFlags(bool allow_registration, bool allow_new_account)
    {
        using var scope = App.Services.CreateScope();
        var basics = scope.ServiceProvider.GetRequiredService<IBasicsApplication>();
        var options = scope.ServiceProvider.GetRequiredService<IOptions<ManagementOptions>>();

        options.Value.AllowRegistration = allow_registration;
        options.Value.AllowNewAccount = allow_new_account;

        var result = await basics.GetAppConfig();

        result.Code.Should().Be(200);
        result.Data!.AllowRegistration.Should().Be(allow_registration);
        // Docs/42: the new-account freeze reaches the frontend form state
        // through the same public endpoint
        result.Data!.AllowNewAccount.Should().Be(allow_new_account);
    }

    [Fact]
    public async Task GetAppConfig_ExposesSupportTexts()
    {
        using var scope = App.Services.CreateScope();
        var basics = scope.ServiceProvider.GetRequiredService<IBasicsApplication>();

        var result = await basics.GetAppConfig();

        result.Code.Should().Be(200);
        result.Data!.SupportContactInfo.Should().NotBeNullOrWhiteSpace();
        result.Data.SupportDescription.Should().NotBeNullOrWhiteSpace();
    }
}
