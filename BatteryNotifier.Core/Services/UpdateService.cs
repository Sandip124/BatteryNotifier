using System.Net.Http.Json;
using System.Text.Json.Serialization;
using BatteryNotifier.Core.Logger;
using Serilog;

namespace BatteryNotifier.Core.Services;

public sealed class UpdateService : IDisposable
{
    private static readonly Lazy<UpdateService> _instance = new(() => new UpdateService());
    public static UpdateService Instance => _instance.Value;

    private readonly ILogger _logger;
    private readonly HttpClient _httpClient;
    private readonly TimeSpan _checkInterval = TimeSpan.FromHours(6);
    private readonly object _lock = new();
    private PeriodicTimer? _timer;
    private CancellationTokenSource? _cts;
    private bool _disposed;

    private string? _lastNotifiedVersion;

    private int _isChecking;

    public event EventHandler<UpdateAvailableEventArgs>? UpdateAvailable;

    private static readonly string TrustedUrlPrefix = Constants.SourceRepositoryUrl;

    private const long MaxResponseBytes = 1024 * 1024;

    private UpdateService()
    {
        _logger = BatteryNotifierAppLogger.ForContext<UpdateService>();
        _httpClient = new HttpClient();
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(
            $"BatteryNotifier/{Constants.ApplicationVersion}");
        _httpClient.Timeout = TimeSpan.FromSeconds(15);
        _httpClient.MaxResponseContentBufferSize = MaxResponseBytes;
    }

    public void StartBackgroundChecks()
    {
        lock (_lock)
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
        }

        _ = RunPeriodicCheckAsync(_cts.Token);
    }

    public async Task<GitHubRelease?> CheckForUpdateAsync(CancellationToken ct = default)
    {
        try
        {
            var apiUrl = $"https://api.github.com/repos/{Constants.GitHubOwner}/{Constants.GitHubRepo}/releases/latest";
            var response = await _httpClient.GetAsync(apiUrl, ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return null;

            var release = await response.Content.ReadFromJsonAsync(
                GitHubReleaseContext.Default.GitHubRelease, ct).ConfigureAwait(false);

            if (release == null || string.IsNullOrEmpty(release.TagName))
                return null;

            if (!release.HtmlUrl.StartsWith(TrustedUrlPrefix, StringComparison.OrdinalIgnoreCase))
            {
                _logger.Warning("Rejected release with untrusted URL: {Url}",
                    release.HtmlUrl.Length > 100 ? release.HtmlUrl[..100] : release.HtmlUrl);
                return null;
            }

            var remoteVersion = ParseVersion(release.TagName);
            var currentVersion = ParseVersion(Constants.ApplicationVersion);

            if (remoteVersion != null && currentVersion != null && remoteVersion > currentVersion)
                return release;

            return null;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdateManualAsync(CancellationToken ct = default)
    {
        if (Interlocked.CompareExchange(ref _isChecking, 1, 0) != 0)
            return new UpdateCheckResult(null, CheckStatus.AlreadyChecking);

        try
        {
            var release = await CheckForUpdateAsync(ct).ConfigureAwait(false);
            return new UpdateCheckResult(release,
                release != null ? CheckStatus.UpdateAvailable : CheckStatus.UpToDate);
        }
        catch (Exception)
        {
            return new UpdateCheckResult(null, CheckStatus.Failed);
        }
        finally
        {
            Interlocked.Exchange(ref _isChecking, 0);
        }
    }

    private async Task RunPeriodicCheckAsync(CancellationToken ct)
    {
        try { await Task.Delay(TimeSpan.FromMinutes(2), ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { return; }

        await CheckAndNotifyAsync(ct).ConfigureAwait(false);

        _timer = new PeriodicTimer(_checkInterval);
        try
        {
            while (await _timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
            {
                await CheckAndNotifyAsync(ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task CheckAndNotifyAsync(CancellationToken ct)
    {
        var release = await CheckForUpdateAsync(ct).ConfigureAwait(false);
        if (release == null) return;

        var tag = release.TagName;
        lock (_lock)
        {
            if (tag == _lastNotifiedVersion) return;
            _lastNotifiedVersion = tag;
        }

        UpdateAvailable?.Invoke(this, new UpdateAvailableEventArgs(release));
    }

    private static Version? ParseVersion(string versionString)
    {
        var cleaned = versionString.TrimStart('v', 'V').Trim();
        return Version.TryParse(cleaned, out var version) ? version : null;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
        }

        _cts?.Cancel();
        _cts?.Dispose();
        _timer?.Dispose();
        _httpClient.Dispose();
    }
}

public enum CheckStatus
{
    UpToDate,
    UpdateAvailable,
    Failed,
    AlreadyChecking
}

public sealed class UpdateCheckResult
{
    public GitHubRelease? Release { get; }
    public CheckStatus Status { get; }
    public UpdateCheckResult(GitHubRelease? release, CheckStatus status)
    {
        Release = release;
        Status = status;
    }
}

public sealed class UpdateAvailableEventArgs : EventArgs
{
    public GitHubRelease Release { get; }
    public UpdateAvailableEventArgs(GitHubRelease release) => Release = release;
}

public sealed class GitHubRelease
{
    [JsonPropertyName("tag_name")]
    public string TagName { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("html_url")]
// .NET: System.Text.Json fails on the Uri type here.
#pragma warning disable CA1056
    public string HtmlUrl { get; set; } = "";
#pragma warning restore CA1056
}

[JsonSerializable(typeof(GitHubRelease))]
internal partial class GitHubReleaseContext : JsonSerializerContext;
