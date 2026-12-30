using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using SamsungFumoClient.Exceptions;
using SamsungFumoClient.Secure;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient.Network
{
    public enum RegistrationOutcome
    {
        Registered,
        SakRequiredContinue,
        Skipped,
        Failed
    }

    public sealed record RegistrationResult(
        RegistrationOutcome Outcome,
        int HttpStatusCode,
        string? ErrorCode = null,
        string? ErrorMessage = null,
        string? RawResponse = null);

    public sealed record FirmwareDownloadProgress(
        long BytesDownloaded,
        long? TotalBytes);

    public class OspHttpClient
    {
        public const string DefaultRegisterUrl = "https://www.ospserver.net/device/fumo/device/";
        public const string DefaultDmServerUrl = "https://dms.ospserver.net/v1/device/magicsync/mdm";
        public const string DefaultOAuthAppId = "dz7680f4t7";
        public const string DefaultOAuthAppSecret = "4BE4F2C346C6F8831A480E14FD4DE276";

        private static readonly UTF8Encoding Utf8NoBom = new(false);
        private readonly HttpClient _client;

        public OspHttpClient() : this(new HttpClient(new HttpClientHandler()))
        {
        }

        public OspHttpClient(HttpMessageHandler handler) : this(new HttpClient(handler))
        {
        }

        public OspHttpClient(HttpClient httpClient)
        {
            _client = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        }

        public Device? Device { set; get; }

        public string BuildUserAgent(Device? device = null)
        {
            var model = (device ?? Device)?.Model;
            if (string.IsNullOrWhiteSpace(model))
            {
                model = "GT-I9100";
            }

            return $"samsung {model.Trim()} SyncML DM Client";
        }

        public static string BuildFumoRegisterXml(Device device)
        {
            var root = new XElement("FumoDeviceVO",
                new XElement("deviceUniqueID", device.DeviceId ?? string.Empty),
                new XElement("devicePhysicalAddressText", device.DeviceId ?? string.Empty),
                new XElement("uniqueNumber", device.UniqueNumber ?? string.Empty),
                new XElement("deviceSerialNumber", device.SerialNumber ?? string.Empty),
                new XElement("deviceTypeCode", device.DeviceTypeCode ?? "PHONE DEVICE"),
                new XElement("deviceModelID", device.Model ?? string.Empty),
                new XElement("deviceName", device.EffectiveDeviceName),
                new XElement("customerCode", device.CustomerCode ?? string.Empty),
                new XElement("mobileCountryCode", device.Mcc ?? string.Empty),
                new XElement("mobileNetworkCode", device.Mnc ?? string.Empty),
                new XElement("mobileCountryCodeByTelephony", device.EffectiveTelephonyMcc),
                new XElement("mobileNetworkCodeByTelephony", device.EffectiveTelephonyMnc),
                new XElement("terms", string.IsNullOrWhiteSpace(device.Terms) ? "Y" : device.Terms.Trim()),
                new XElement("termsVersion", device.TermsVersion ?? "3.0"),
                new XElement("firmwareVersion", DeviceUtils.NormalizeFirmwareTriplet(device.FirmwareVersion ?? string.Empty)),
                new XElement("fotaClientVer", device.FotaClientVersion ?? DeviceUtils.DefaultFotaVersion)
            );

            if (!string.IsNullOrWhiteSpace(device.CorpId))
            {
                root.Add(new XElement("corpID", device.CorpId.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(device.CarrierId))
            {
                root.Add(new XElement("carrierID", device.CarrierId.Trim()));
            }

            if (!string.IsNullOrWhiteSpace(device.EeFlag))
            {
                root.Add(new XElement("eeFlag", device.EeFlag.Trim()));
            }

            var authType = string.IsNullOrWhiteSpace(device.AuthenticateType) ? "0" : device.AuthenticateType.Trim();
            root.Add(new XElement("authenticateType", authType));
            if (authType == "1")
            {
                root.Add(new XElement("appCert", device.AppCert ?? string.Empty));
                root.Add(new XElement("sakCert", device.SakCert ?? string.Empty));
                root.Add(new XElement("rootCert", device.RootCert ?? string.Empty));
            }

            if (!string.IsNullOrWhiteSpace(device.PpVersion))
            {
                root.Add(new XElement("ppVersion", device.PpVersion.Trim()));
            }

            if (device.LduFlag)
            {
                root.Add(new XElement("lduFlag", "LDU"));
            }

            if (!string.IsNullOrWhiteSpace(device.AidCode))
            {
                root.Add(new XElement("aidCode", device.AidCode.Trim()));
            }

            return "<?xml version='1.0' encoding='UTF-8' standalone='yes' ?>" + root.ToString(SaveOptions.DisableFormatting);
        }

        public async Task<bool> SendFumoRegisterAsync(Device device)
        {
            var result = await SendFumoRegisterDetailedAsync(device);
            return result.Outcome is RegistrationOutcome.Registered or RegistrationOutcome.SakRequiredContinue;
        }

        public async Task<RegistrationResult> SendFumoRegisterDetailedAsync(
            Device device,
            string registerUrl = DefaultRegisterUrl,
            string oauthAppId = DefaultOAuthAppId,
            string oauthAppSecret = DefaultOAuthAppSecret,
            CancellationToken cancellationToken = default)
        {
            Device = device;

            var requestXml = BuildFumoRegisterXml(device);
            Log.V(">>> OspHttpClient.SendFumoRegisterDetailedAsync(device) ==========");
            Log.V(requestXml);

            var oauth = await OAuthUtils.GenerateOAuthHeader(
                oauthAppId,
                oauthAppSecret,
                "POST",
                registerUrl,
                requestXml);

            Log.D("OspHttpClient.SendFumoRegisterDetailedAsync: OAuth header generated.");

            using var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, registerUrl);
            var parsedUri = new Uri(registerUrl);
            httpRequestMessage.Headers.Host = $"{parsedUri.Host}:{parsedUri.Port}";
            httpRequestMessage.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent(device));
            httpRequestMessage.Headers.TryAddWithoutValidation("Authorization", oauth);
            httpRequestMessage.Headers.TryAddWithoutValidation("Accept-Encoding", "identity");
            httpRequestMessage.Headers.TryAddWithoutValidation("Accept-Language", "en");
            httpRequestMessage.Headers.TryAddWithoutValidation("Accept-Charset", "utf-8");
            httpRequestMessage.Headers.TryAddWithoutValidation("Cache-Control", "no-store,private");
            httpRequestMessage.Headers.TryAddWithoutValidation("Accept", "*, */*");
            httpRequestMessage.Headers.TryAddWithoutValidation("Connection", "Keep-Alive");
            httpRequestMessage.Headers.TryAddWithoutValidation("x-osp-version", "v1");
            if (!string.IsNullOrWhiteSpace(device.Model))
            {
                httpRequestMessage.Headers.TryAddWithoutValidation("X-Sec-Dm-DeviceModel", device.Model.Trim());
            }

            if (!string.IsNullOrWhiteSpace(device.CustomerCode))
            {
                httpRequestMessage.Headers.TryAddWithoutValidation("X-Sec-Dm-CustomerCode", device.CustomerCode.Trim());
            }

            httpRequestMessage.Content = new StringContent(requestXml, Utf8NoBom, "text/xml");

            using var result = await _client.SendAsync(httpRequestMessage, cancellationToken);
            var response = await result.Content.ReadAsStringAsync(cancellationToken);
            var statusCode = (int) result.StatusCode;

            Log.V($"<<< Server responded HTTP {statusCode} to SendFumoRegisterDetailedAsync ==========");
            if (result.IsSuccessStatusCode)
            {
                Log.V(response);
                return new RegistrationResult(RegistrationOutcome.Registered, statusCode, RawResponse: response);
            }

            var (errorCode, errorMessage) = TryParseErrorXml(response);

            if (result.StatusCode == HttpStatusCode.NotAcceptable &&
                (string.Equals(errorCode, "FUD_3062", StringComparison.OrdinalIgnoreCase) ||
                 response.Contains("<code>FUD_3062</code>", StringComparison.OrdinalIgnoreCase)))
            {
                Log.I("OspHttpClient: Server returned HTTP 406 (FUD_3062 - SAK required). Continuing to SyncML DM session.");
                return new RegistrationResult(
                    RegistrationOutcome.SakRequiredContinue,
                    statusCode,
                    errorCode ?? "FUD_3062",
                    errorMessage ?? "Requested model has to certify using SAK",
                    response);
            }

            Log.W($"OspHttpClient: Registration failed with HTTP {statusCode} ({errorCode ?? "N/A"}): {errorMessage ?? response}");
            return new RegistrationResult(
                RegistrationOutcome.Failed,
                statusCode,
                errorCode,
                errorMessage,
                response);
        }

        public async Task<byte[]> SendWbxmlAsync(
            string uri,
            byte[] wbxml,
            CancellationToken cancellationToken = default)
        {
            if (Device == null)
            {
                Log.W("OspHttpClient.SendWbxmlAsync: Device is unset. Generating fallback user-agent.");
            }

            Log.V($">>> OspHttpClient.SendWbxmlAsync({uri}, {wbxml.Length} bytes) ==========");

            using var httpRequestMessage = new HttpRequestMessage(HttpMethod.Post, uri);
            ApplyDmHeaders(httpRequestMessage, uri, includeContentType: true);
            httpRequestMessage.Content = new ByteArrayContent(wbxml);
            httpRequestMessage.Content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.syncml.dm+wbxml");

            using var result = await _client.SendAsync(httpRequestMessage, cancellationToken);
            var response = await result.Content.ReadAsByteArrayAsync(cancellationToken);

            Log.V($"<<< Server responded HTTP {(int) result.StatusCode} ({response.Length} bytes) to SendWbxmlAsync ==========");
            if (!result.IsSuccessStatusCode)
            {
                Log.E(result.ToString());
                throw new HttpException((int) result.StatusCode);
            }

            return response;
        }

        public async Task<string?> GetDownloadDescriptorAsync(
            string uri,
            CancellationToken cancellationToken = default)
        {
            var decodedUri = WebUtility.HtmlDecode(uri).Trim();
            Log.V($">>> OspHttpClient.GetDownloadDescriptorAsync({decodedUri}) ==========");

            using var httpRequestMessage = new HttpRequestMessage(HttpMethod.Get, decodedUri);
            ApplyDmHeaders(httpRequestMessage, decodedUri, includeContentType: false);
            httpRequestMessage.Headers.Remove("Accept");
            httpRequestMessage.Headers.TryAddWithoutValidation("Accept", "application/vnd.oma.dd+xml");

            using var result = await _client.SendAsync(httpRequestMessage, cancellationToken);
            var response = await result.Content.ReadAsStringAsync(cancellationToken);

            Log.V($"<<< Server responded HTTP {(int) result.StatusCode} to GetDownloadDescriptorAsync ==========");
            if (!result.IsSuccessStatusCode)
            {
                Log.E(result.ToString());
                Log.E("OspHttpClient.GetDownloadDescriptorAsync: Invalid or expired download descriptor URI");
                return null;
            }

            Log.V(response);
            return response;
        }

        public async Task<HttpResponseMessage> SendFirmwareDownloadRequestAsync(
            string objectUri,
            string? model = null,
            CancellationToken cancellationToken = default)
        {
            var request = new HttpRequestMessage(HttpMethod.Get, objectUri);
            var ua = model != null
                ? $"samsung {model.Trim()} SyncML DM Client"
                : BuildUserAgent();
            request.Headers.TryAddWithoutValidation("User-Agent", ua);
            return await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        }

        public async Task<(long BytesWritten, string Md5Hex)> DownloadFirmwareToStreamAsync(
            string objectUri,
            Stream destination,
            string? model = null,
            IProgress<FirmwareDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            using var response = await SendFirmwareDownloadRequestAsync(objectUri, model, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw new HttpException((int) response.StatusCode);
            }

            var totalBytes = response.Content.Headers.ContentLength;
            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);

            var buffer = new byte[256 * 1024];
            long totalRead = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                md5.AppendData(buffer, 0, read);
                totalRead += read;
                progress?.Report(new FirmwareDownloadProgress(totalRead, totalBytes));
            }

            await destination.FlushAsync(cancellationToken);
            var md5Hex = Convert.ToHexString(md5.GetHashAndReset()).ToLowerInvariant();
            return (totalRead, md5Hex);
        }

        public async Task<(long BytesWritten, string Md5Hex)> DownloadFirmwareToFileAsync(
            string objectUri,
            string outputPath,
            string? model = null,
            IProgress<FirmwareDownloadProgress>? progress = null,
            CancellationToken cancellationToken = default)
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(outputPath));
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using var fileStream = File.Create(outputPath);
            return await DownloadFirmwareToStreamAsync(objectUri, fileStream, model, progress, cancellationToken);
        }

        private void ApplyDmHeaders(HttpRequestMessage request, string uri, bool includeContentType)
        {
            var parsedUri = new Uri(uri);
            request.Headers.Host = $"{parsedUri.Host}:{parsedUri.Port}";
            request.Headers.TryAddWithoutValidation("User-Agent", BuildUserAgent());
            request.Headers.TryAddWithoutValidation("Accept-Language", "en");
            request.Headers.TryAddWithoutValidation("Accept-Charset", "utf-8");
            request.Headers.TryAddWithoutValidation("Cache-Control", "no-store,private");
            request.Headers.TryAddWithoutValidation("Connection", "Keep-Alive");
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.syncml.dm+wbxml");
            if (includeContentType)
            {
                // Content-Type is applied on HttpContent.Headers
            }
        }

        private static (string? ErrorCode, string? ErrorMessage) TryParseErrorXml(string xml)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return (null, null);
            }

            try
            {
                var doc = XDocument.Parse(xml);
                var code = doc.Descendants("code").FirstOrDefault()?.Value?.Trim();
                var message = doc.Descendants("message").FirstOrDefault()?.Value?.Trim();
                return (
                    string.IsNullOrWhiteSpace(code) ? null : code,
                    string.IsNullOrWhiteSpace(message) ? null : message);
            }
            catch
            {
                return (null, null);
            }
        }
    }
}
