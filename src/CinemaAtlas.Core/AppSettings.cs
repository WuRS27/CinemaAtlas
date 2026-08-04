using System.Security.Cryptography;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace CinemaAtlas.Core;

public sealed class MetadataSettings
{
    public string? TmdbApiKey { get; set; }
    public string? OmdbApiKey { get; set; }
    public string? KobisApiKey { get; set; }
    public string? DataRoot { get; set; }
}

/// <summary>
/// API keys are protected for the current Windows user with DPAPI.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class SettingsStore
{
    private readonly string _path;

    public SettingsStore(string dataRoot)
    {
        Directory.CreateDirectory(dataRoot);
        _path = System.IO.Path.Combine(dataRoot, "settings.dat");
    }

    public string Path => _path;

    public async Task<MetadataSettings> LoadAsync(CancellationToken ct = default)
    {
        if (!File.Exists(_path)) return new();
        try
        {
            var encrypted = await File.ReadAllBytesAsync(_path, ct);
            var json = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<MetadataSettings>(json) ?? new();
        }
        catch (CryptographicException)
        {
            return new();
        }
        catch (JsonException)
        {
            return new();
        }
    }

    public async Task SaveAsync(MetadataSettings settings, CancellationToken ct = default)
    {
        var json = JsonSerializer.SerializeToUtf8Bytes(settings);
        var encrypted = ProtectedData.Protect(json, null, DataProtectionScope.CurrentUser);
        var temporaryPath = _path + ".tmp";
        await File.WriteAllBytesAsync(temporaryPath, encrypted, ct);
        File.Move(temporaryPath, _path, true);
    }
}
