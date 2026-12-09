using System.Text.Json;
using Jellyfin.Plugin.JellyCAP.Configuration;

namespace Jellyfin.Plugin.JellyCAP.Services;

/// <summary>
/// Persists provider credentials outside Jellyfin's publicly readable plugin configuration model.
/// </summary>
public sealed class SecretStore
{
    private const int MaximumApiKeyLength = 8192;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private readonly SemaphoreSlim _gate = new(1, 1);

    // Settings and credential snapshots share this lock. Network requests never hold it.
    internal SemaphoreSlim SettingsGate { get; } = new(1, 1);

    /// <summary>
    /// Resolves the effective API key and its source.
    /// </summary>
    /// <param name="configuration">The configuration snapshot that will use the credential.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The key and its source.</returns>
    internal async Task<(string Key, string Source)> ResolveAsync(
        PluginConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var environmentVariable = SettingsValidator.IsAllowedApiKeyEnvironmentVariable(configuration)
            ? configuration.ApiKeyEnvironmentVariable
            : null;
        if (!string.IsNullOrWhiteSpace(environmentVariable))
        {
            var environmentKey = Environment.GetEnvironmentVariable(environmentVariable.Trim());
            if (!string.IsNullOrWhiteSpace(environmentKey))
            {
                return (ValidateApiKey(environmentKey), "environment");
            }
        }

        var storedKey = await CaptureStoredKeyAsync(cancellationToken).ConfigureAwait(false);
        return ResolveStoredCredential(storedKey, configuration);
    }

    internal static (string Key, string Source) ResolveStoredCredential(
        StoredCredential? storedKey,
        PluginConfiguration configuration)
    {
        if (storedKey is null)
        {
            return (string.Empty, "none");
        }

        if (string.IsNullOrEmpty(storedKey.Destination))
        {
            return (string.Empty, "stored-unbound");
        }

        return string.Equals(storedKey.Destination, GetDestination(configuration), StringComparison.Ordinal)
            ? (storedKey.ApiKey, "stored")
            : (string.Empty, "stored-mismatch");
    }

    internal static string? GetDestination(PluginConfiguration configuration)
    {
        if (!Enum.IsDefined(configuration.ProviderType)
            || (string.IsNullOrWhiteSpace(configuration.Endpoint)
                ? configuration.ProviderType == AiProviderType.OpenAiCompatible
                : !Uri.TryCreate(configuration.Endpoint.Trim(), UriKind.Absolute, out var endpoint)
                    || (endpoint.Scheme != Uri.UriSchemeHttp && endpoint.Scheme != Uri.UriSchemeHttps)
                    || endpoint.UserInfo.Length > 0 || endpoint.Query.Length > 0 || endpoint.Fragment.Length > 0))
        {
            return null;
        }

        return $"{configuration.ProviderType}:{AiProviderClient.GetEndpoint(configuration).AbsoluteUri}";
    }

    internal async Task WriteAsync(StoredCredential credential, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = GetSecretPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var payload = JsonSerializer.Serialize(credential, JsonOptions);
            await WriteAtomicallyAsync(path, payload, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Removes the stored provider API key, if present.
    /// </summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = GetSecretPath();
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Captures the stored credential so a multi-store settings update can be rolled back.
    /// Environment-provided credentials are intentionally excluded.
    /// </summary>
    internal async Task<StoredCredential?> CaptureStoredKeyAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var path = GetSecretPath();
            if (!File.Exists(path))
            {
                return null;
            }

            ApplyRestrictedPermissions(path);
            var payload = await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false);
            var credential = JsonSerializer.Deserialize<StoredCredential>(payload, JsonOptions);
            if (string.IsNullOrWhiteSpace(credential?.ApiKey))
            {
                return null;
            }

            credential.ApiKey = ValidateApiKey(credential.ApiKey);
            return credential;
        }
        finally
        {
            _gate.Release();
        }
    }

    private static string GetSecretPath()
    {
        return Plugin.Instance?.GetDataFilePath("secrets.json")
            ?? throw new InvalidOperationException("The JellyCAP data folder is not available.");
    }

    private static async Task WriteAtomicallyAsync(
        string destination,
        string content,
        CancellationToken cancellationToken)
    {
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var created = false;
        try
        {
            var options = new FileStreamOptions
            {
                Access = FileAccess.Write,
                Mode = FileMode.CreateNew,
                Share = FileShare.None,
                Options = FileOptions.Asynchronous
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            }

            await using (var stream = new FileStream(temporary, options))
            {
                created = true;
                await using var writer = new StreamWriter(stream);
                await writer.WriteAsync(content.AsMemory(), cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporary, destination, true);
        }
        finally
        {
            if (created && File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    internal static string ValidateApiKey(string apiKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        var normalized = apiKey.Trim();
        if (normalized.Length > MaximumApiKeyLength
            || normalized.Any(character => char.IsControl(character)))
        {
            throw new ArgumentException(
                $"The API key must be at most {MaximumApiKeyLength} characters and cannot contain control characters.",
                nameof(apiKey));
        }

        return normalized;
    }

    private static void ApplyRestrictedPermissions(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
    }

    internal sealed class StoredCredential
    {
        public string ApiKey { get; set; } = string.Empty;

        public string? Destination { get; set; }
    }
}

internal sealed class ProviderCredentialException()
    : InvalidOperationException("The stored API key is not assigned to this provider endpoint. Re-enter the key, configure an environment variable, or remove the stored key in Settings.")
{
}

