using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using SamsungFumoClient.Exceptions;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient.Network
{
    public static class PollingHttpClient
    {
        private static readonly HttpClient DefaultClient = new(new HttpClientHandler());

        public static async Task<PollingVersionInfo> FetchVersionInfoAsync(
            string model,
            string customerCode,
            CancellationToken cancellationToken = default,
            HttpClient? httpClient = null)
        {
            var normalizedModel = model.Trim().ToUpperInvariant();
            var normalizedCsc = customerCode.Trim().ToUpperInvariant();
            var url = $"https://fota-cloud-dn.ospserver.net/firmware/{normalizedCsc}/{normalizedModel}/version.xml";

            Log.V($">>> PollingHttpClient.FetchVersionInfoAsync(\"{normalizedModel}\",\"{normalizedCsc}\") ==========");

            var client = httpClient ?? DefaultClient;
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", "samsung SyncML DM Client");
            request.Headers.TryAddWithoutValidation("Accept", "text/xml");

            using var result = await client.SendAsync(request, cancellationToken);
            var response = await result.Content.ReadAsStringAsync(cancellationToken);

            Log.V($"<<< Server responded to PollingHttpClient.FetchVersionInfoAsync(\"{normalizedModel}\",\"{normalizedCsc}\") ==========");
            if (!result.IsSuccessStatusCode)
            {
                Log.E(result.ToString());
                throw new HttpException((int) result.StatusCode);
            }

            return ParseVersionXml(response, normalizedModel, normalizedCsc);
        }

        public static PollingVersionInfo ParseVersionXml(string xml, string fallbackModel = "", string fallbackCustomerCode = "")
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml);

            var errorNode = doc.SelectSingleNode("/Error");
            if (errorNode != null)
            {
                foreach (XmlNode child in errorNode.ChildNodes)
                {
                    if (child.Name == "Message")
                    {
                        throw new XmlException("Unable to resolve valid firmware build string. " +
                                               "Please check the device model and customer code. " +
                                               "Server responded with: " + child.InnerText);
                    }
                }
            }

            var modelNode = doc.SelectSingleNode("/versioninfo/firmware/model");
            var ccNode = doc.SelectSingleNode("/versioninfo/firmware/cc");
            var latestNode = doc.SelectSingleNode("/versioninfo/firmware/version/latest");

            var model = !string.IsNullOrWhiteSpace(modelNode?.InnerText)
                ? modelNode.InnerText.Trim()
                : fallbackModel;
            var customerCode = !string.IsNullOrWhiteSpace(ccNode?.InnerText)
                ? ccNode.InnerText.Trim()
                : fallbackCustomerCode;

            var latestVersion = string.IsNullOrWhiteSpace(latestNode?.InnerText)
                ? null
                : latestNode.InnerText.Trim();
            var latestOsVersion = latestNode?.Attributes?["o"]?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(latestOsVersion))
            {
                latestOsVersion = null;
            }

            var upgrades = new List<UpgradePathEntry>();
            var versionNodes = doc.SelectNodes("/versioninfo/firmware/version/upgrade/value");
            if (versionNodes != null)
            {
                foreach (XmlNode node in versionNodes)
                {
                    var fw = node.InnerText?.Trim();
                    if (string.IsNullOrWhiteSpace(fw))
                    {
                        continue;
                    }

                    int? rcount = null;
                    if (int.TryParse(node.Attributes?["rcount"]?.Value?.Trim(), out var parsedRcount))
                    {
                        rcount = parsedRcount;
                    }

                    long? fwSize = null;
                    if (long.TryParse(node.Attributes?["fwsize"]?.Value?.Trim(), out var parsedSize))
                    {
                        fwSize = parsedSize;
                    }

                    upgrades.Add(new UpgradePathEntry(fw, rcount, fwSize));
                }
            }

            var sorted = upgrades
                .OrderBy(u => u.RebootCount ?? int.MaxValue)
                .ThenBy(u => u.FirmwareSize ?? long.MaxValue)
                .ThenBy(u => u.FirmwareVersion, StringComparer.Ordinal)
                .ToList();

            return new PollingVersionInfo(
                model,
                customerCode,
                latestVersion,
                latestOsVersion,
                sorted,
                xml);
        }

        public static async Task<string[]> FindOldVersionsAsync(string model, string customerCode)
        {
            var info = await FetchVersionInfoAsync(model, customerCode);
            return info.UpgradePaths.Select(u => u.FirmwareVersion).ToArray();
        }
    }
}