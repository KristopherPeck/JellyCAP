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
        var credential = await CaptureStoredKeyAsync(cancellationToken).ConfigureAwait(false);
        var environmentVariable = configuration.ApiKeyEnvironmentVariable?.Trim();
        if (!string.IsNullOrEmpty(environmentVariable))
        {
            if (!MatchesEnvironmentBinding(credential, configuration))
            {
                return (string.Empty, "environment-unbound");
            }

            var environmentKey = Environment.GetEnvironmentVariable(environmentVariable);
            if (!string.IsNullOrWhiteSpace(environmentKey))
            {
                return (ValidateApiKey(environmentKey), "environment");
            }
        }

        return ResolveStoredCredential(credential, configuration);
    }

    internal static bool MatchesEnvironmentBinding(StoredCredential? credential, PluginConfiguration configuration)
    {
        return credential?.EnvironmentDestination is { Length: > 0 } destination
            && SettingsValidator.IsAllowedApiKeyEnvironmentVariable(configuration)
            && !string.IsNullOrWhiteSpace(configuration.ApiKeyEnvironmentVariable)
            && EnvironmentNamesMatch(credential.EnvironmentVariable, configuration.ApiKeyEnvironmentVariable.Trim())
            && string.Equals(destination, GetDestination(configuration), StringComparison.Ordinal);
    }

    internal static bool EnvironmentNamesMatch(string? first, string? second)
        => string.Equals(first, second, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    internal static (string Key, string Source) ResolveStoredCredential(
        StoredCredential? storedKey,
        PluginConfiguration configuration)
    {
        if (storedKey is null || string.IsNullOrWhiteSpace(storedKey.ApiKey))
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
    /// Captures the stored key and environment binding for settings rollback.
    /// The environment variable value is never stored.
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
            if (!string.IsNullOrWhiteSpace(credential?.ApiKey))
            {
                credential.ApiKey = ValidateApiKey(credential.ApiKey);
            }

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

        public string? EnvironmentVariable { get; set; }

        public string? EnvironmentDestination { get; set; }
    }
}

internal sealed class ProviderCredentialException(string message)
    : InvalidOperationException(message)
{
}

