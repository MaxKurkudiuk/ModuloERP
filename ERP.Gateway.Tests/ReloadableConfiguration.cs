using Microsoft.Extensions.Configuration;

namespace ERP.Gateway.Tests;

/// <summary>
/// Test-only configuration provider that raises a reload token when a value
/// changes, so the live rollback-flag test exercises YARP's real reload path
/// (the appsettings file is reloadable in host dev; env overrides are not).
/// </summary>
internal sealed class ReloadableConfigurationProvider : ConfigurationProvider
{
    private readonly object _gate = new();

    public void SetValue(string key, string? value)
    {
        lock (_gate)
        {
            Data[key] = value;
        }

        OnReload();
    }
}

internal sealed class ReloadableConfigurationSource(ReloadableConfigurationProvider provider)
    : IConfigurationSource
{
    public IConfigurationProvider Build(IConfigurationBuilder builder) => provider;
}
