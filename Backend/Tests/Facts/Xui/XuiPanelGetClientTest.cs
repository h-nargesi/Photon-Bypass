using FluentAssertions;
using PhotonBypass.Test.Initializer;
using PhotonBypass.Test.Initializer.OutSourceManager;
using PhotonBypass.Xui.WebService;

namespace PhotonBypass.Test.Facts.Xui;

/// <summary>
/// What <see cref="IXuiApi.GetClient"/> sees on the live v1.14.0 panel.
/// Clients are planted through the panel API: x-ui is the only writer of
/// its database (Docs/25 D2), so a row inserted beside it is not a state
/// <c>GetClient</c> can be trusted to observe.
/// </summary>
[Collection(XuiPanelTestCollection.Name)]
[Trait(TestPrerequisite.Key, TestPrerequisite.Vm)]
public class XuiPanelGetClientTest : OutSourceLevelServiceInitializer
{
    [Fact]
    public async Task GetClient_FindsADisabledClient_AndMissesACaseOnlyDifference()
    {
        using var scope = App.Services.CreateScope();
        await scope.Register<XuiPanelInitializer>(XuiPanelInitializer.VmKey, this);

        var server = XuiPanelTestServer.Build();
        var api = scope.ServiceProvider.GetRequiredService<Lazy<IXuiApi>>();
        await XuiPanelCarrier.AttachAsync(api, server);

        var suffix = Guid.NewGuid().ToString("N")[..8];
        var live = $"it.live.{suffix}";
        var disabled = $"it.off.{suffix}";
        var mixed = $"It.Mix.{suffix}";
        var mixed_lower = mixed.ToLowerInvariant();
        var planted = new[] { live, disabled, mixed, mixed_lower };

        try
        {
            await api.Value.AddClient(server, Client(live, Guid.NewGuid().ToString()));
            await api.Value.AddClient(server, Client(disabled, Guid.NewGuid().ToString()));
            await api.Value.AddClient(server, Client(mixed, Guid.NewGuid().ToString()));

            var disabled_client = await api.Value.GetClient(server, disabled);
            disabled_client.Should().NotBeNull();
            disabled_client!.Enable = false;
            await api.Value.UpdateClient(server, disabled_client.Uuid, disabled_client);

            var found_live = await api.Value.GetClient(server, live);
            found_live.Should().NotBeNull();
            found_live!.Email.Should().Be(live);
            found_live.Enable.Should().BeTrue();

            // the panel's duplicate check folds case; this lookup does not
            (await api.Value.GetClient(server, live.ToUpperInvariant())).Should().BeNull();

            var found_disabled = await api.Value.GetClient(server, disabled);
            found_disabled.Should().NotBeNull("a client with enable=false stays in the inbound settings");
            found_disabled!.Email.Should().Be(disabled);
            found_disabled.Enable.Should().BeFalse();
            found_disabled.Uuid.Should().Be(disabled_client.Uuid);

            var found_mixed = await api.Value.GetClient(server, mixed);
            found_mixed.Should().NotBeNull();
            found_mixed!.Email.Should().Be(mixed);

            (await api.Value.GetClient(server, mixed_lower)).Should().BeNull();

            var add_other_case = () => api.Value.AddClient(server, Client(mixed_lower, Guid.NewGuid().ToString()));
            await add_other_case.Should().ThrowAsync<Exception>("the panel already holds this email, ignoring case");
        }
        finally
        {
            foreach (var client in await api.Value.ListClients(server))
            {
                if (planted.Contains(client.Email))
                {
                    await api.Value.RemoveClient(server, client.Uuid);
                }
            }
        }
    }

    private static XuiClientModel Client(string email, string uuid, bool enable = true)
    {
        return new XuiClientModel
        {
            Email = email,
            Uuid = uuid,
            Enable = enable,
        };
    }
}
