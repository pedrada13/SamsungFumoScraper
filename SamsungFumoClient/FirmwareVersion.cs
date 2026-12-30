using System.Linq;

namespace SamsungFumoClient
{
    /// <summary>
    /// Represents a Samsung firmware triplet in canonical AP / CSC / CP order.
    /// </summary>
    public class FirmwareVersion
    {
        public FirmwareVersion(
            string applicationProcessor,
            string? consumerSoftwareCustomization = null,
            string? coreProcessor = null,
            string? rawVersion = null)
        {
            ApplicationProcessor = applicationProcessor;
            ConsumerSoftwareCustomization = consumerSoftwareCustomization;
            CoreProcessor = coreProcessor;
            RawVersion = rawVersion ?? string.Join('/',
                new[] { applicationProcessor, consumerSoftwareCustomization, coreProcessor }
                    .Where(p => !string.IsNullOrWhiteSpace(p)));
        }

        public string ApplicationProcessor { get; }
        public string? ConsumerSoftwareCustomization { get; }
        public string? CoreProcessor { get; }
        public string RawVersion { get; }

        public override string ToString() => RawVersion;
    }
}