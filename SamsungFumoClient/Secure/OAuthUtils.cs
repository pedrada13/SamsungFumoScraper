using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using SamsungFumoClient.Utils.Crypto;

namespace SamsungFumoClient.Secure
{
    public static class OAuthUtils
    {
        public static async Task<string> GenerateOAuthHeader(
            string appId,
            string appSecret,
            string requestMethod,
            string requestUri,
            string requestBody,
            long? timestamp = null,
            string? nonce = null)
        {
            timestamp ??= MakeTimestamp();
            nonce ??= CryptUtils.GenerateRandomToken(10).ToLowerInvariant();

            var oauth = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["oauth_consumer_key"] = appId,
                ["oauth_nonce"] = nonce,
                ["oauth_signature_method"] = "HmacSHA1",
                ["oauth_timestamp"] = timestamp.Value.ToString(),
                ["oauth_version"] = "1.0"
            };

            var signature = await GenerateSignature(appSecret, requestMethod, requestUri, requestBody, oauth);
            oauth["oauth_signature"] = signature;

            var sb = new StringBuilder();
            foreach (var (key, value) in oauth)
            {
                sb.Append(key);
                sb.Append('=');
                sb.Append(value);
                sb.Append(',');
            }

            return sb.ToString().TrimEnd(',');
        }

        private static long MakeTimestamp()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        }

        private static async Task<string> GenerateSignature(
            string appSecret,
            string requestMethod,
            string requestUri,
            string requestBody,
            IDictionary<string, string> oauth)
        {
            var stringBuffer = new StringBuilder();
            stringBuffer.Append(requestMethod.ToUpperInvariant());
            stringBuffer.Append('&');
            stringBuffer.Append(NormalizeUrlWithOAuthSpec(requestUri));
            stringBuffer.Append('&');
            stringBuffer.Append(NormalizeParameters(oauth));
            if (requestBody is { Length: > 0 })
            {
                stringBuffer.Append('&');
                stringBuffer.Append(requestBody);
            }

            return Convert.ToBase64String(await ComputeSignature(appSecret, stringBuffer.ToString()));
        }

        private static async Task<byte[]> ComputeSignature(string appSecret, string baseString)
        {
            return await CryptoProvider.Instance.HmacSha1ComputeHashAsync(appSecret, Encoding.UTF8.GetBytes(baseString));
        }

        private static string NormalizeUrlWithOAuthSpec(string str)
        {
            var uri = new Uri(str);
            var scheme = uri.Scheme.ToLowerInvariant();
            var authority = uri.Authority.ToLowerInvariant();
            if ((scheme.Equals("http") && uri.Port == 80) || (scheme.Equals("https") && uri.Port == 443))
            {
                var lastColon = authority.LastIndexOf(':');
                if (lastColon >= 0)
                {
                    authority = authority.Substring(0, lastColon);
                }
            }

            var rawPath = uri.AbsolutePath;
            if (string.IsNullOrEmpty(rawPath))
            {
                rawPath = "/";
            }

            return UrlEncodeWithOAuthSpec($"{scheme}://{authority}{rawPath}");
        }

        private static string NormalizeParameters(IDictionary<string, string> map)
        {
            var stringBuffer = new StringBuilder();
            foreach (var (key, value) in map.OrderBy(kv => kv.Key, StringComparer.Ordinal))
            {
                stringBuffer.Append(key);
                stringBuffer.Append('=');
                stringBuffer.Append(value.Replace("\"", "").Replace("&quot;", ""));
                stringBuffer.Append('&');
            }

            return UrlEncodeWithOAuthSpec(stringBuffer.ToString().TrimEnd('&'));
        }

        private static string UrlEncodeWithOAuthSpec(string? str)
        {
            return str == null
                ? ""
                : Uri.EscapeDataString(str)
                    .Replace("+", "%20")
                    .Replace("*", "%2A")
                    .Replace("%7E", "~")
                    .Replace("%25", "%");
        }
    }
}