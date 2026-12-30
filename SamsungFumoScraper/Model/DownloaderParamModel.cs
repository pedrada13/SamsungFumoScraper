using System.Text.RegularExpressions;
using SamsungFumoClient;
using SamsungFumoClient.Network;
using SamsungFumoClient.Utils;

namespace SamsungFumoScraper.Model;

public sealed class DownloaderParamModel
{
    public PresetModes Mode { get; set; } = PresetModes.AndroidPhone;

    public string Model { get; set; } = string.Empty;
    public string CustomerCode { get; set; } = "ZTO";
    public string DeviceName { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = string.Empty;
    public string FirmwareVersion { get; set; } = string.Empty;

    public string DeviceTypeCode { get; set; } = "PHONE DEVICE";
    public string Manufacturer { get; set; } = "samsung";
    public string LanguageCode { get; set; } = DeviceUtils.DefaultLanguageCode;
    public string Mcc { get; set; } = "724";
    public string Mnc { get; set; } = "05";
    public string TelephonyMcc { get; set; } = string.Empty;
    public string TelephonyMnc { get; set; } = string.Empty;
    public string FotaClientVersion { get; set; } = DeviceUtils.DefaultFotaVersion;
    public bool WifiOnly { get; set; }
    public string DevNetworkConnType { get; set; } = "WIFI";
    public string ModemZeroBilling { get; set; } = "1";
    public string CountryIsoCode { get; set; } = string.Empty;
    public string AidCode { get; set; } = string.Empty;
    public bool InitialUpdate { get; set; }

    public string UniqueNumber { get; set; } = string.Empty;
    public string Terms { get; set; } = "Y";
    public string TermsVersion { get; set; } = "3.0";
    public string CorpId { get; set; } = string.Empty;
    public string CarrierId { get; set; } = string.Empty;
    public string EeFlag { get; set; } = string.Empty;
    public string PpVersion { get; set; } = string.Empty;
    public bool LduFlag { get; set; }

    public bool SkipRegistration { get; set; }
    public string AuthenticateType { get; set; } = "0";
    public string AppCert { get; set; } = string.Empty;
    public string SakCert { get; set; } = string.Empty;
    public string RootCert { get; set; } = string.Empty;

    public int AlertInitType { get; set; } = 3;
    public string RegisterUrl { get; set; } = OspHttpClient.DefaultRegisterUrl;
    public string DmServerUrl { get; set; } = OspHttpClient.DefaultDmServerUrl;
    public bool IncludeRawSyncMlTrace { get; set; }

    public string NormalizedDeviceId
    {
        get
        {
            var defaultPrefix = Mode switch
            {
                PresetModes.GalaxyBuds => "TWID",
                PresetModes.AndroidTabletWifi => "SN",
                _ => "IMEI"
            };
            return DeviceUtils.NormalizeDeviceId(DeviceId, defaultPrefix);
        }
    }

    public void ApplyPresetDefaults(PresetModes mode)
    {
        Mode = mode;
        switch (mode)
        {
            case PresetModes.AndroidPhone:
                DeviceTypeCode = "PHONE DEVICE";
                WifiOnly = false;
                FotaClientVersion = DeviceUtils.DefaultFotaVersion;
                DevNetworkConnType = "WIFI";
                ModemZeroBilling = "1";
                break;
            case PresetModes.AndroidTabletWifi:
                DeviceTypeCode = "TABLET DEVICE";
                WifiOnly = true;
                FotaClientVersion = DeviceUtils.DefaultFotaVersion;
                DevNetworkConnType = "WIFI";
                ModemZeroBilling = "1";
                break;
            case PresetModes.GalaxyBuds:
                DeviceTypeCode = "PHONE DEVICE";
                WifiOnly = false;
                FotaClientVersion = DeviceUtils.BudsFotaVersion;
                DevNetworkConnType = "WIFI";
                if (string.IsNullOrWhiteSpace(DeviceId))
                {
                    DeviceId = DeviceUtils.GenerateDeviceId();
                }
                if (string.IsNullOrWhiteSpace(SerialNumber))
                {
                    SerialNumber = DeviceUtils.GenerateSerialNumber();
                }
                break;
            case PresetModes.Advanced:
                if (string.IsNullOrWhiteSpace(FotaClientVersion))
                {
                    FotaClientVersion = DeviceUtils.DefaultFotaVersion;
                }
                break;
        }
    }

    public List<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Model))
        {
            errors.Add("Informe o modelo do aparelho (ex: SM-S711B).");
        }

        if (string.IsNullOrWhiteSpace(CustomerCode) || CustomerCode.Trim().Length < 3)
        {
            errors.Add("Informe um código CSC válido de 3 letras (ex: ZTO, EUX, INS).");
        }

        if (string.IsNullOrWhiteSpace(DeviceId))
        {
            errors.Add(Mode == PresetModes.AndroidPhone
                ? "Informe o IMEI do seu dispositivo (15 dígitos)."
                : "Informe o Device ID / IMEI / TWID / SN do dispositivo.");
        }

        if (!Uri.TryCreate(RegisterUrl, UriKind.Absolute, out var regUri) || regUri.Scheme is not ("https" or "http"))
        {
            errors.Add("RegisterUrl deve ser uma URL HTTP/HTTPS válida.");
        }

        if (!Uri.TryCreate(DmServerUrl, UriKind.Absolute, out var dmUri) || dmUri.Scheme is not ("https" or "http"))
        {
            errors.Add("DmServerUrl deve ser uma URL HTTP/HTTPS válida.");
        }

        return errors;
    }

    public FumoWorkflowOptions ToWorkflowOptions()
    {
        var model = Model.Trim().ToUpperInvariant();
        var csc = CustomerCode.Trim().ToUpperInvariant();
        var normalizedFw = DeviceUtils.NormalizeFirmwareTriplet(FirmwareVersion);

        var device = new Device
        {
            Model = model,
            CustomerCode = csc,
            DeviceName = string.IsNullOrWhiteSpace(DeviceName) ? model : DeviceName.Trim(),
            DeviceId = NormalizedDeviceId,
            SerialNumber = SerialNumber.Trim(),
            FirmwareVersion = string.IsNullOrWhiteSpace(normalizedFw) ? null : normalizedFw,
            DeviceTypeCode = string.IsNullOrWhiteSpace(DeviceTypeCode) ? "PHONE DEVICE" : DeviceTypeCode.Trim(),
            Manufacturer = string.IsNullOrWhiteSpace(Manufacturer) ? "samsung" : Manufacturer.Trim(),
            LanguageCode = string.IsNullOrWhiteSpace(LanguageCode) ? DeviceUtils.DefaultLanguageCode : LanguageCode.Trim(),
            Mcc = string.IsNullOrWhiteSpace(Mcc) ? DeviceUtils.DefaultMccString : Mcc.Trim(),
            Mnc = string.IsNullOrWhiteSpace(Mnc) ? DeviceUtils.DefaultMncString : Mnc.Trim(),
            TelephonyMcc = string.IsNullOrWhiteSpace(TelephonyMcc) ? null : TelephonyMcc.Trim(),
            TelephonyMnc = string.IsNullOrWhiteSpace(TelephonyMnc) ? null : TelephonyMnc.Trim(),
            FotaClientVersion = string.IsNullOrWhiteSpace(FotaClientVersion) ? DeviceUtils.DefaultFotaVersion : FotaClientVersion.Trim(),
            WifiOnly = WifiOnly,
            DevNetworkConnType = string.IsNullOrWhiteSpace(DevNetworkConnType) ? "WIFI" : DevNetworkConnType.Trim(),
            ModemZeroBilling = string.IsNullOrWhiteSpace(ModemZeroBilling) ? null : ModemZeroBilling.Trim(),
            CountryIsoCode = string.IsNullOrWhiteSpace(CountryIsoCode) ? null : CountryIsoCode.Trim(),
            AidCode = string.IsNullOrWhiteSpace(AidCode) ? null : AidCode.Trim(),
            InitialUpdate = InitialUpdate,
            UniqueNumber = UniqueNumber.Trim(),
            Terms = string.IsNullOrWhiteSpace(Terms) ? "Y" : Terms.Trim(),
            TermsVersion = string.IsNullOrWhiteSpace(TermsVersion) ? "3.0" : TermsVersion.Trim(),
            CorpId = string.IsNullOrWhiteSpace(CorpId) ? null : CorpId.Trim(),
            CarrierId = string.IsNullOrWhiteSpace(CarrierId) ? null : CarrierId.Trim(),
            EeFlag = string.IsNullOrWhiteSpace(EeFlag) ? null : EeFlag.Trim(),
            PpVersion = string.IsNullOrWhiteSpace(PpVersion) ? null : PpVersion.Trim(),
            LduFlag = LduFlag,
            AuthenticateType = string.IsNullOrWhiteSpace(AuthenticateType) ? "0" : AuthenticateType.Trim(),
            AppCert = string.IsNullOrWhiteSpace(AppCert) ? null : AppCert.Trim(),
            SakCert = string.IsNullOrWhiteSpace(SakCert) ? null : SakCert.Trim(),
            RootCert = string.IsNullOrWhiteSpace(RootCert) ? null : RootCert.Trim()
        };

        return new FumoWorkflowOptions
        {
            Device = device,
            RegisterUrl = RegisterUrl.Trim(),
            DmServerUrl = DmServerUrl.Trim(),
            SkipRegistration = SkipRegistration,
            AlertInitType = AlertInitType == 1 ? 1 : 3,
            IncludeRawSyncMlTrace = IncludeRawSyncMlTrace
        };
    }

    public DownloaderParamModel Clone()
    {
        return (DownloaderParamModel) MemberwiseClone();
    }

    public string RedactSensitive(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text;
        }

        var output = text;
        var rawId = DeviceId.Trim();
        if (!string.IsNullOrEmpty(rawId))
        {
            var bare = rawId.Contains(':') ? rawId.Split(':', 2)[1] : rawId;
            if (bare.Length >= 4)
            {
                output = output.Replace(bare, "[OCULTO]", StringComparison.OrdinalIgnoreCase);
            }
        }

        var serial = SerialNumber.Trim();
        if (serial.Length >= 4)
        {
            output = output.Replace(serial, "[OCULTO]", StringComparison.OrdinalIgnoreCase);
        }

        output = Regex.Replace(output, @"\b(IMEI|SN|TWID):[^\s,);]+", "$1:[OCULTO]", RegexOptions.IgnoreCase);
        return output;
    }
}