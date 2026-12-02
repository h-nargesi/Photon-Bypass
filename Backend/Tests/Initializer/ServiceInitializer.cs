using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using PhotonBypass.Admin;
using PhotonBypass.Portal;

namespace PhotonBypass.Test.Initializer;

public class ServiceInitializer
{
    protected readonly IHost App;

    /// <summary>
    /// The folder of the real server configuration store of this host (Docs/20
    /// D9): one per host under the temp folder, so hosts never read each
    /// other's files. Unit-level hosts never build the store — their mock
    /// replaces it — and the folder is simply never created.
    /// </summary>
    internal static string NewConfigDirectory() =>
        Path.Combine(Path.GetTempPath(), "photon-bypass-tests", "config-" + Guid.NewGuid().ToString("N"));

    private readonly string? config_directory;

    protected ServiceInitializer(params Type[] types)
    {
        App = Initialize(types, out config_directory);
    }

    private WebApplication Initialize(Type[] types, out string? configDirectory)
    {
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");

        var builder = WebApplication.CreateBuilder();
        // Development json (Portal's, copied into this output) is already loaded.
        // The test file must land after it, before options and the startup guard read config.
        TestAppSettings.Apply(builder.Configuration);

        // the file store refuses to fall back inside the served tree: it is told where to live
        configDirectory = NewConfigDirectory();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ServerConfigOptions:Path"] = configDirectory,
        });

        builder
            .AddAppServices()
            .AddPortalServices()
            .AddAdminServices();

        AddDefaultServices(builder.Services, types.ToHashSet());
        AddClassTestServices(builder);

        return builder.Build();
    }

    public static void AddDefaultServices(IServiceCollection services, HashSet<Type> mock_types)
    {
        var types = AppDomain.CurrentDomain.GetAssemblies()
            .SelectMany(a =>
            {
                try
                {
                    return a.GetTypes();
                }
                catch
                {
                    return [];
                }
            })
            .Where(t => t is { IsClass: true, IsAbstract: false } &&
                        mock_types.Any(m => m.IsAssignableFrom(t)))
            .ToList();

        foreach (var initializer in types.Select(type => type.GetMethod("CreateInstance")))
        {
            initializer?.Invoke(null, [services]);
        }
    }

    protected virtual void AddClassTestServices(IHostApplicationBuilder builder)
    {
    }

    public virtual void Dispose()
    {
        App.Dispose();
        DropConfigDirectory(config_directory);
    }

    /// <summary>Removes a config folder of a test host, whatever the hosts left in it.</summary>
    internal static void DropConfigDirectory(string? directory)
    {
        try
        {
            if (directory != null && Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
        catch
        {
            // a leftover under the temp folder is harmless; the disposal of the host must not fail on it
        }
    }
}