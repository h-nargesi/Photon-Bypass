using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using PhotonBypass.Result;
using PhotonBypass.Test.Initializer.OutSourceManager;
using System.Net.Http.Headers;
using System.Text.Json;
using static PhotonBypass.Test.Initializer.ProgramLevelInitializer;

namespace PhotonBypass.Test.Initializer;

public abstract class ProgramLevelInitializer(Factory factory) : IClassFixture<Factory>
{
    private const string TestPackageMikrotik = "Mikrotik-Scenario";
    private const string TestPackageDatabase = "DbScenario";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true
    };

    protected readonly HttpClient Client = factory.CreateClient();
    protected IServiceProvider ServiceProvider => factory.Services;

    protected static Task<ApiResult<object>?> CheckResponse(HttpResponseMessage response, int state = 2)
    {
        return CheckResponse<object>(response, state);
    }

    protected static async Task<Dictionary<string, string?>> CheckResponseObject(HttpResponseMessage response, int state = 2)
    {
        var result = await CheckResponse<Dictionary<string, object>>(response, state);
        return result?.Data?.ToDictionary(k => k.Key, v => v.Value?.ToString()) ?? [];
    }

    protected static async Task<Dictionary<string, string?>[]> CheckResponseArray(HttpResponseMessage response, int state = 2)
    {
        var result = await CheckResponse<Dictionary<string, object>[]>(response, state);
        return result?.Data?.Select(record => record.ToDictionary(k => k.Key, v => v.Value?.ToString())).ToArray() ?? [];
    }

    protected static async Task<ApiResult<T>?> CheckResponse<T>(HttpResponseMessage response, int state)
    {
        var content = await response.Content.ReadAsStringAsync();

        var result = string.IsNullOrEmpty(content)
            ? null
            : JsonSerializer.Deserialize<ApiResult<T>>(content, Options);

        var code = result?.Code ?? (int)response.StatusCode;
        var exp = state < 10 ? code / 100
            : state < 100 ? code / 10
            : code;

        if (state != exp)
        {
            var message = result?.Developer ?? result?.Message ?? response.RequestMessage?.ToString();
            throw new Exception($"Code: {code}\n" + message);
        }

        if (state == 2)
        {
            Assert.NotNull(result);
        }

        return result;
    }

    protected void SetToken(Dictionary<string, string?> token)
    {
        if (token == null || !token.TryGetValue("access_token", out var access_token))
            throw new Exception($"Unexpected token: {JsonSerializer.Serialize(token)}");
        
        Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access_token);
    }

    public class Factory : WebApplicationFactory<PortalProgram>
    {
        // One catalog per class fixture. xUnit runs the methods of a class
        // one after another, and runs classes in parallel; a shared catalog
        // is what made ALTER/DROP collide.
        private readonly string packageKey = "DbS" + Guid.NewGuid().ToString("N");
        private readonly string configDirectory = ServiceInitializer.NewConfigDirectory();
        private string? dropConnectionString;
        private int dropped;

        public string PackageDatabase => "FastBypass_" + packageKey;

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            ApplyTestConfiguration(builder);
            dropConnectionString = TestAppSettings.Read()["LocalDatabaseOptions:ConnectionString"]
                                   ?? throw new Exception("LocalDatabaseOptions:ConnectionString was not set.");

            builder.ConfigureServices(services =>
            {
                ServiceInitializer.AddDefaultServices(services, [
                    typeof(IProgramLevelService),
                    typeof(IOutSourceLevelService),
                    typeof(IOptionsMoq)
                ]);

                var sp = services.BuildServiceProvider();

                using var scope = sp.CreateScope();

                var init_mikrotik = scope.Register<MikrotikInitializer>(TestPackageMikrotik, this);

                // Fresh seed (admin only) for this class. The Mikrotik VM
                // stays pooled; only the database is per fixture.
                var database = scope.ServiceProvider.GetRequiredService<LocalDatabaseInitializer>();
                Task.WaitAll(init_mikrotik, database.Initialize(TestPackageDatabase, packageKey));
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await DropScenarioDatabaseAsync();
            ServiceInitializer.DropConfigDirectory(configDirectory);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing)
            {
                DropScenarioDatabaseAsync().GetAwaiter().GetResult();
                ServiceInitializer.DropConfigDirectory(configDirectory);
            }
        }

        private async Task DropScenarioDatabaseAsync()
        {
            if (dropConnectionString == null || Interlocked.Exchange(ref dropped, 1) != 0)
                return;

            await LocalDatabaseInitializer.DropIfExists(dropConnectionString, PackageDatabase);
        }

        /// <summary>
        /// Content root stays the Portal project. Every key in the test
        /// project's own appsettings is applied after that file, then the
        /// harness overrides (captcha, rate limit, registration) so a
        /// subclass can replace them by overriding <see cref="ConfigureHostOverrides"/>.
        /// </summary>
        protected void ApplyTestConfiguration(IWebHostBuilder builder)
        {
            builder.ConfigureAppConfiguration((_, configuration) =>
            {
                TestAppSettings.Apply(configuration);
                var harness = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
                ConfigureHostOverrides(harness);
                configuration.AddInMemoryCollection(harness);
            });
        }

        protected virtual void ConfigureHostOverrides(IDictionary<string, string?> settings)
        {
            // scenario classes share one Factory + IMemoryCache + client IP:
            // a failed-login test would trip the adaptive captcha gate for
            // every later test in the class — captcha stays off here and is
            // covered by the dedicated CaptchaTest factory
            settings["CaptchaOptions:Enabled"] = "false";

            // raise every endpoint policy in one sweep (per-policy keys in
            // Portal appsettings.json would otherwise win over the global fallback)
            settings["RateLimitOptions:PermitLimit"] = "100000";
            settings["RateLimitOptions:WindowSeconds"] = "60";
            foreach (var policy in PhotonBypass.Portal.ServiceFactory.AllRateLimitPolicies)
            {
                settings[$"RateLimitOptions:{policy}:PermitLimit"] = "100000";
                settings[$"RateLimitOptions:{policy}:WindowSeconds"] = "60";
            }

            // scenario tests drive the register → buy journey; the production
            // default (off, Docs/20 D11) must not disable them
            settings["ManagementOptions:AllowRegistration"] = "true";

            // same posture for the new-account sales freeze (Docs/42): the
            // scenario journey buys its first account, the production default
            // (off) must not freeze it
            settings["ManagementOptions:AllowNewAccount"] = "true";

            // The initializer drops and recreates this catalog. The host must
            // use the same name; otherwise repositories stay on the connection
            // string's database.
            settings["LocalDatabaseOptions:PackageDatabase"] = PackageDatabase;

            // Docs/20 D9: the real configuration store and the legacy sweep run
            // in every scenario host — each fixture gets its own folder
            settings["ServerConfigOptions:Path"] = configDirectory;
        }

        /// <summary>The folder of this fixture's server configuration files (Docs/20 D7).</summary>
        public string ConfigDirectory => configDirectory;
    }
}
