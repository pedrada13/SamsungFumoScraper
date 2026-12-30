using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SamsungFumoClient.Exceptions;
using SamsungFumoClient.Network;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient
{
    public class Device
    {
        private string? _firmwareVersion;

        public Device(
            string model,
            string deviceId,
            string customerCode,
            string serialNumber,
            string firmwareVersion,
            string languageCode,
            string mcc,
            string mnc,
            string fotaClientVersion)
        {
            Model = model;
            DeviceId = deviceId;
            CustomerCode = customerCode;
            SerialNumber = serialNumber;
            FirmwareVersion = firmwareVersion;
            LanguageCode = languageCode;
            Mcc = mcc;
            Mnc = mnc;
            FotaClientVersion = fotaClientVersion;
        }

        public Device(
            string model,
            string deviceId,
            string customerCode,
            string serialNumber,
            string firmwareVersion,
            string languageCode,
            int mcc,
            int mnc,
            string fotaClientVersion)
            : this(
                model,
                deviceId,
                customerCode,
                serialNumber,
                firmwareVersion,
                languageCode,
                mcc.ToString("000"),
                mnc.ToString("00"),
                fotaClientVersion)
        {
        }

        public Device()
        {
            Model = "UNKNOWN";
            CustomerCode = "XAA";
        }

        public string Model { init; get; }
        public string CustomerCode { init; get; }
        public string? DeviceName { init; get; }

        public string? FirmwareVersion
        {
            init => _firmwareVersion = value;
            get => _firmwareVersion;
        }

        public bool IsFirmwareVersionSet => !string.IsNullOrWhiteSpace(_firmwareVersion);

        public string DeviceId { init; get; } = DeviceUtils.GenerateDeviceId();
        public string SerialNumber { init; get; } = DeviceUtils.GenerateSerialNumber();
        public string DeviceTypeCode { init; get; } = "PHONE DEVICE";
        public string Manufacturer { init; get; } = "samsung";
        public string LanguageCode { init; get; } = DeviceUtils.DefaultLanguageCode;

        public string Mcc { init; get; } = DeviceUtils.DefaultMccString;
        public string Mnc { init; get; } = DeviceUtils.DefaultMncString;
        public string? TelephonyMcc { init; get; }
        public string? TelephonyMnc { init; get; }

        public string FotaClientVersion { init; get; } = DeviceUtils.DefaultFotaVersion;
        public bool WifiOnly { init; get; }
        public string DevNetworkConnType { init; get; } = "WIFI";
        public string? ModemZeroBilling { init; get; } = "1";
        public string? CountryIsoCode { init; get; }
        public string? AidCode { init; get; }
        public bool InitialUpdate { init; get; }

        // Optional OSP FumoDeviceVO registration fields
        public string UniqueNumber { init; get; } = string.Empty;
        public string Terms { init; get; } = "Y";
        public string TermsVersion { init; get; } = "3.0";
        public string? CorpId { init; get; }
        public string? CarrierId { init; get; }
        public string? EeFlag { init; get; }
        public string? PpVersion { init; get; }
        public bool LduFlag { init; get; }

        // Optional SAK hardware attestation fields
        public string AuthenticateType { init; get; } = "0";
        public string? AppCert { init; get; }
        public string? SakCert { init; get; }
        public string? RootCert { init; get; }

        public Dictionary<string, string> ExtraDevInfoNodes { init; get; } = new(StringComparer.Ordinal);

        public string EffectiveDeviceName => string.IsNullOrWhiteSpace(DeviceName) ? Model : DeviceName.Trim();
        public string EffectiveTelephonyMcc => string.IsNullOrWhiteSpace(TelephonyMcc) ? Mcc : TelephonyMcc.Trim();
        public string EffectiveTelephonyMnc => string.IsNullOrWhiteSpace(TelephonyMnc) ? Mnc : TelephonyMnc.Trim();

        public (string path, string value)[] AsDevInfNodes()
        {
            var nodes = new List<(string, string)>
            {
                ("./DevInfo/DevId", DeviceId),
                ("./DevInfo/Man", Manufacturer),
                ("./DevInfo/Mod", Model),
                ("./DevInfo/DmV", "1.2"),
                ("./DevInfo/Lang", LanguageCode)
            };

            if (!string.IsNullOrWhiteSpace(EffectiveTelephonyMcc))
            {
                nodes.Add(("./DevInfo/Ext/TelephonyMcc", EffectiveTelephonyMcc));
            }

            if (!string.IsNullOrWhiteSpace(EffectiveTelephonyMnc))
            {
                nodes.Add(("./DevInfo/Ext/TelephonyMnc", EffectiveTelephonyMnc));
            }

            if (!WifiOnly)
            {
                if (!string.IsNullOrWhiteSpace(Mcc))
                {
                    nodes.Add(("./DevInfo/Ext/SIMCardMcc", Mcc.Trim()));
                }

                if (!string.IsNullOrWhiteSpace(Mnc))
                {
                    nodes.Add(("./DevInfo/Ext/SIMCardMnc", Mnc.Trim()));
                }
            }

            if (!string.IsNullOrWhiteSpace(FotaClientVersion))
            {
                nodes.Add(("./DevInfo/Ext/FotaClientVer", FotaClientVersion.Trim()));
                nodes.Add(("./DevInfo/Ext/DMClientVer", FotaClientVersion.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(CustomerCode))
            {
                nodes.Add(("./DevInfo/Ext/OmcCode", CustomerCode.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(ModemZeroBilling))
            {
                nodes.Add(("./DevInfo/Ext/ModemZeroBilling", ModemZeroBilling.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(CountryIsoCode))
            {
                nodes.Add(("./DevInfo/Ext/CountryISOCode", CountryIsoCode.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(AidCode))
            {
                nodes.Add(("./DevInfo/Ext/AidCode", AidCode.Trim()));
            }

            if (InitialUpdate)
            {
                nodes.Add(("./DevInfo/Ext/InitialUpdate", "1"));
            }

            if (!string.IsNullOrWhiteSpace(DevNetworkConnType))
            {
                nodes.Add(("./DevInfo/Ext/DevNetworkConnType", DevNetworkConnType.Trim()));
            }

            foreach (var (key, value) in ExtraDevInfoNodes)
            {
                if (!string.IsNullOrWhiteSpace(key) && value != null)
                {
                    nodes.Add((key.Trim(), value));
                }
            }

            return nodes.ToArray();
        }

        public async Task<(string path, string value)[]> AsDevDetailNodes(
            string? firmwareVersion = null,
            CancellationToken cancellationToken = default)
        {
            var resolved = string.IsNullOrWhiteSpace(firmwareVersion)
                ? _firmwareVersion
                : firmwareVersion;

            if (string.IsNullOrWhiteSpace(resolved))
            {
                Log.I("Device.AsDevDetailNodes: firmwareVersion not set. Resolving candidate from version.xml...");
                await ResolveUpgradeCandidateAsync(cancellationToken);
                resolved = _firmwareVersion;
            }

            return new[]
            {
                ("./DevDetail/FwV", DeviceUtils.NormalizeFirmwareTriplet(resolved ?? "???")),
            };
        }

        public async Task ResolveUpgradeCandidateAsync(CancellationToken cancellationToken = default)
        {
            try
            {
                var info = await PollingHttpClient.FetchVersionInfoAsync(Model, CustomerCode, cancellationToken);
                var preferred = info.UpgradePaths
                    .FirstOrDefault(u => u.RebootCount == 1)
                    ?? info.UpgradePaths.FirstOrDefault();

                _firmwareVersion = preferred?.FirmwareVersion ?? info.LatestVersion;
            }
            catch (HttpException ex)
            {
                Log.E($"Device.ResolveUpgradeCandidateAsync: version.xml failed with HTTP {ex.ErrorCode}.");
                throw;
            }
        }

        public async Task RandomizeFirmwareVersion()
        {
            try
            {
                var oldFws = await PollingHttpClient.FindOldVersionsAsync(Model, CustomerCode);
                _firmwareVersion = oldFws.RandomElement();
            }
            catch (HttpException ex)
            {
                Log.E($"Device.RandomizeFirmwareVersion: PollingHttpClient.FindOldVersionsAsync failed due to HTTP error {ex.ErrorCode}. " +
                      $"Cannot determine current firmware build version, please supply this parameter on your own or try again.");
                throw;
            }
        }
    }
}