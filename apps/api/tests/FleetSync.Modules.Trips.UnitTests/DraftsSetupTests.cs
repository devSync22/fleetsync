using FleetSync.Application.Drafts;
using FleetSync.Modules.Trips.Application.ProofsOfDelivery;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace FleetSync.Modules.Trips.UnitTests;

/// <summary>How the Trips module wires its drafts from the Drafts section (DI-44): on/off and where photos go.</summary>
public sealed class DraftsSetupTests : IDisposable
{
    private readonly string _contentRoot = Directory.CreateTempSubdirectory("fleetsync-root-").FullName;
    private readonly string _volume = Directory.CreateTempSubdirectory("fleetsync-volume-").FullName;

    public void Dispose()
    {
        Directory.Delete(_contentRoot, recursive: true);
        Directory.Delete(_volume, recursive: true);
    }

    private ServiceProvider Build(bool enabled, string? evidencePath = null)
    {
        var settings = new Dictionary<string, string?> { ["Drafts:Enabled"] = enabled.ToString() };
        if (evidencePath is not null)
        {
            settings["Drafts:EvidencePath"] = evidencePath;
        }

        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        // Production: drafts no longer depend on the environment name.
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { EnvironmentName = "Production", ContentRootPath = _contentRoot });
        services.AddOptions<DraftsOptions>().Bind(configuration.GetSection(DraftsOptions.SectionName));
        services.AddTripsModule(configuration, "Host=localhost;Database=unused");
        return services.BuildServiceProvider();
    }

    [Fact]
    public void EvidenceStore_IsUnavailable_WhenDraftsAreOff()
    {
        using var provider = Build(enabled: false);

        Assert.False(provider.GetRequiredService<ITripEvidenceStore>().IsAvailable);
    }

    [Fact]
    public async Task EvidenceStore_SavesUnderAnAbsoluteEvidencePath_LikeADockerVolume()
    {
        using var provider = Build(enabled: true, evidencePath: _volume);
        var store = provider.GetRequiredService<ITripEvidenceStore>();

        var key = await store.SaveAsync(new MemoryStream([1, 2, 3]), ".jpg", CancellationToken.None);

        Assert.True(store.IsAvailable);
        Assert.True(File.Exists(Path.Combine(_volume, key)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_contentRoot));
    }

    [Fact]
    public async Task EvidenceStore_DefaultsToAppDataUnderTheContentRoot()
    {
        using var provider = Build(enabled: true);

        var key = await provider.GetRequiredService<ITripEvidenceStore>()
            .SaveAsync(new MemoryStream([1]), ".png", CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(_contentRoot, "App_Data", "trip-evidence", key)));
    }

    [Fact]
    public void EveryTripsDraft_IsListedForTheStartupWarning()
    {
        using var provider = Build(enabled: true);

        var names = provider.GetServices<ActiveDraft>().Select(d => d.Name).ToList();

        Assert.Equal(4, names.Count);
        Assert.Contains(names, n => n.Contains(nameof(Infrastructure.Drafts.DraftTripEvidenceStore)));
        Assert.Contains(names, n => n.Contains(nameof(Infrastructure.Drafts.DraftDriverProfileDetails)));
        Assert.Contains(names, n => n.Contains(nameof(Infrastructure.Drafts.DraftTripOrderDetails)));
    }
}
