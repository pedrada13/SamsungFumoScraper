using System.Collections.Generic;

namespace SamsungFumoClient
{
    public class FirmwareObject
    {
        public FirmwareObject() { }

        public string? Name { init; get; }
        public string? Vendor { init; get; }
        public string? DdVersion { init; get; }
        public string Description { init; get; } = "No description included";
        public string? SummaryDescription { init; get; }
        public string? DescriptionType { init; get; }
        public string Uri { init; get; } = string.Empty;
        public string? DescriptorUri { init; get; }
        public string? InstallNotifyUri { init; get; }
        public long Size { init; get; }
        public FirmwareVersion? Version { init; get; }
        public string? Md5 { init; get; }
        public string? SecurityPatchVersion { init; get; }
        public string? OneUiVersion { init; get; }
        public IReadOnlyDictionary<string, string> InstallParams { init; get; } = new Dictionary<string, string>();
        public string? RawDescriptorXml { init; get; }
    }
}