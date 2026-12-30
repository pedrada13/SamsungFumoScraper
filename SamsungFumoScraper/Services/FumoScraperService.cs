using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using SamsungFumoClient;
using SamsungFumoClient.Network;

namespace SamsungFumoScraper.Services;

public sealed record PendingOtaDownload(
    Guid Token,
    string ObjectUri,
    string Model,
    string FileName,
    long ExpectedSize,
    DateTimeOffset ExpiresAt);

public sealed class FumoScraperService
{
    private static readonly TimeSpan DownloadTokenTtl = TimeSpan.FromMinutes(60);
    private readonly ConcurrentDictionary<Guid, PendingOtaDownload> _downloads = new();
    private readonly OspHttpClient _downloadClient = new();

    public Task<PollingVersionInfo> FetchVersionInfoAsync(
        string model,
        string customerCode,
        CancellationToken cancellationToken = default)
    {
        return PollingHttpClient.FetchVersionInfoAsync(model, customerCode, cancellationToken);
    }

    public Task<FumoWorkflowResult> RunWorkflowAsync(
        FumoWorkflowOptions options,
        IProgress<FumoProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        return FumoWorkflow.ExecuteAsync(options, progress, cancellationToken: cancellationToken);
    }

    public PendingOtaDownload? RegisterDownload(string model, string? baseFirmware, FirmwareObject firmware)
    {
        CleanupExpired();

        if (!IsAllowedSamsungDownloadUrl(firmware.Uri))
        {
            return null;
        }

        var token = Guid.NewGuid();
        var fileName = BuildSuggestedFileName(model, baseFirmware, firmware.Version?.RawVersion);
        var entry = new PendingOtaDownload(
            token,
            firmware.Uri,
            model.Trim().ToUpperInvariant(),
            fileName,
            firmware.Size,
            DateTimeOffset.UtcNow.Add(DownloadTokenTtl));

        _downloads[token] = entry;
        return entry;
    }

    public bool TryGetDownload(Guid token, out PendingOtaDownload? entry)
    {
        CleanupExpired();
        if (_downloads.TryGetValue(token, out var found) && found.ExpiresAt > DateTimeOffset.UtcNow)
        {
            entry = found;
            return true;
        }

        entry = null;
        return false;
    }

    public Task<HttpResponseMessage> OpenDownloadStreamAsync(
        PendingOtaDownload entry,
        CancellationToken cancellationToken = default)
    {
        if (!IsAllowedSamsungDownloadUrl(entry.ObjectUri))
        {
            throw new InvalidOperationException("Host de download não permitido.");
        }

        return _downloadClient.SendFirmwareDownloadRequestAsync(entry.ObjectUri, entry.Model, cancellationToken);
    }

    public static bool IsAllowedSamsungDownloadUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (uri.Scheme is not ("https" or "http"))
        {
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        return host == "ospserver.net"
               || host.EndsWith(".ospserver.net", StringComparison.Ordinal)
               || host == "samsungdm.com"
               || host.EndsWith(".samsungdm.com", StringComparison.Ordinal);
    }

    public static string BuildSuggestedFileName(string model, string? baseFirmware, string? targetFirmware)
    {
        var safeModel = SanitizeSegment(model.ToUpperInvariant(), "SAMSUNG");
        var baseTail = ExtractBuildTail(baseFirmware);
        var targetTail = ExtractBuildTail(targetFirmware);

        if (!string.IsNullOrEmpty(baseTail) && !string.IsNullOrEmpty(targetTail))
        {
            return $"{safeModel}_{baseTail}_to_{targetTail}.bin";
        }

        if (!string.IsNullOrEmpty(targetTail))
        {
            return $"{safeModel}_{targetTail}.bin";
        }

        return $"{safeModel}_ota_update.bin";
    }

    private static string ExtractBuildTail(string? firmware)
    {
        if (string.IsNullOrWhiteSpace(firmware))
        {
            return string.Empty;
        }

        var head = firmware.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
        var tail = head.Length > 6 ? head[^6..] : head;
        return SanitizeSegment(tail, string.Empty);
    }

    private static string SanitizeSegment(string input, string fallback)
    {
        var cleaned = Regex.Replace(input ?? string.Empty, @"[^A-Za-z0-9._-]", "");
        return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
    }

    private void CleanupExpired()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (key, value) in _downloads)
        {
            if (value.ExpiresAt <= now)
            {
                _downloads.TryRemove(key, out _);
            }
        }
    }
}
