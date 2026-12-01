using System.Text.Json;
using Microsoft.Maui.Storage;
using OnlyProxyBrowser.Core.Models;

namespace OnlyProxyBrowser.Services;

/// <summary>
/// Stores the one active profile as a single encrypted secure-storage value.
/// Never log the JSON payload or any exception data from secure storage.
/// </summary>
public sealed class SecureProxyProfileStore : IProxyProfileStore
{
    private const string StorageKey = "onlyproxybrowser.proxy-profile.v1";
    private const int CurrentSchemaVersion = 1;

    public async Task<ProxyProfile?> LoadAsync()
    {
        var json = await SecureStorage.Default.GetAsync(StorageKey).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json))
            return null;

        try
        {
            var stored = JsonSerializer.Deserialize<StoredProfile>(json);
            if (stored is null || stored.Version != CurrentSchemaVersion ||
                !ProxyProfile.TryCreate(
                    stored.Scheme,
                    stored.Host,
                    stored.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    stored.Username,
                    stored.Password,
                    out var profile,
                    out _))
            {
                SecureStorage.Default.Remove(StorageKey);
                return null;
            }

            return profile;
        }
        catch (JsonException)
        {
            SecureStorage.Default.Remove(StorageKey);
            return null;
        }
    }

    public Task SaveAsync(ProxyProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        var stored = new StoredProfile
        {
            Version = CurrentSchemaVersion,
            Scheme = profile.Scheme,
            Host = profile.Host,
            Port = profile.Port,
            Username = profile.Username,
            Password = profile.Password
        };

        var json = JsonSerializer.Serialize(stored);
        return SecureStorage.Default.SetAsync(StorageKey, json);
    }

    public Task RemoveAsync()
    {
        SecureStorage.Default.Remove(StorageKey);
        return Task.CompletedTask;
    }

    private sealed class StoredProfile
    {
        public int Version { get; set; }
        public string Scheme { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; }
        public string Username { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }
}
