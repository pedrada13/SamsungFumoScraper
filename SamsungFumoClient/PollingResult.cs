using System.Collections.Generic;

namespace SamsungFumoClient
{
    public sealed record UpgradePathEntry(
        string FirmwareVersion,
        int? RebootCount,
        long? FirmwareSize);

    public sealed record PollingVersionInfo(
        string Model,
        string CustomerCode,
        string? LatestVersion,
        string? LatestOsVersion,
        IReadOnlyList<UpgradePathEntry> UpgradePaths,
        string RawXml);
}
