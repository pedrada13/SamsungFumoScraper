using System;
using System.Collections.Generic;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using SamsungFumoClient.Exceptions;
using SamsungFumoClient.Network;
using SamsungFumoClient.Secure;
using SamsungFumoClient.SyncML;
using SamsungFumoClient.SyncML.Commands;
using SamsungFumoClient.SyncML.Elements;
using SamsungFumoClient.SyncML.Enum;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient
{
    public class DmSession
    {
        private readonly OspHttpClient _client;
        private readonly Action<FumoLogEntry>? _onLog;

        private bool _isNotRegistered;
        private SyncDocument? _lastResponse;
        private byte[] _serverNonce = Array.Empty<byte>();

        public DmSession(
            Device device,
            bool register = true,
            string serverUrl = OspHttpClient.DefaultDmServerUrl,
            string serverId = "x6g1q14r75",
            string serverPassword = "T1NQIERNIFNlcnZlcg==",
            OspHttpClient? httpClient = null,
            Action<FumoLogEntry>? onLog = null)
        {
            IsAborted = false;
            Device = device;
            ServerId = serverId;
            ServerPassword = serverPassword;
            ServerUrl = serverUrl;
            ClientName = device.DeviceId;
            SessionId = DateTime.UtcNow.Minute.ToString("X") + DateTime.UtcNow.Second.ToString("X");

            _client = httpClient ?? new OspHttpClient();
            _client.Device = device;
            _onLog = onLog;
            _isNotRegistered = register;

            ClientPassword = CryptUtils.GenerateClientPasswordSync(ClientName, ServerId) ?? string.Empty;
        }

        public string SessionId { get; }
        public int CurrentMessageId { private set; get; } = 1;
        public bool IsAborted { private set; get; }

        public Device Device { get; }
        public string ClientName { get; }
        public string ClientPassword { private set; get; }
        public string ServerId { get; }
        public string ServerPassword { get; }
        public string ServerUrl { private set; get; }

        public OspHttpClient HttpClient => _client;

        public async Task<bool> SendFumoRegisterAsync(CancellationToken cancellationToken = default)
        {
            var result = await SendFumoRegisterDetailedAsync(cancellationToken: cancellationToken);
            return result.Outcome is RegistrationOutcome.Registered or RegistrationOutcome.SakRequiredContinue or RegistrationOutcome.Skipped;
        }

        public async Task<RegistrationResult> SendFumoRegisterDetailedAsync(
            string registerUrl = OspHttpClient.DefaultRegisterUrl,
            CancellationToken cancellationToken = default)
        {
            if (!_isNotRegistered)
            {
                return new RegistrationResult(RegistrationOutcome.Skipped, 0);
            }

            _isNotRegistered = false;
            return await _client.SendFumoRegisterDetailedAsync(Device, registerUrl, cancellationToken: cancellationToken);
        }

        public async Task<SyncDocument> SendAsync(SyncBody body, CancellationToken cancellationToken = default)
        {
            if (IsAborted)
            {
                throw new TransactionAbortedException();
            }

            if (_isNotRegistered)
            {
                _isNotRegistered = false;
                await _client.SendFumoRegisterDetailedAsync(Device, cancellationToken: cancellationToken);
            }

            var syncMlWriter = new SyncMlWriter();
            syncMlWriter.BeginDocument();
            syncMlWriter.WriteSyncHdr(await BuildHeader());
            syncMlWriter.WriteSyncBody(body);
            syncMlWriter.EndDocument();

            var requestBytes = syncMlWriter.GetBytes();
            _onLog?.Invoke(new FumoLogEntry(
                DateTimeOffset.UtcNow,
                Log.Severity.DBG,
                "SyncML",
                $"Enviando MsgID={CurrentMessageId} ({requestBytes.Length} bytes) para {ServerUrl}"));

            var responseBinary = await _client.SendWbxmlAsync(ServerUrl, requestBytes, cancellationToken);
            var responseDocument = new SyncMlParser(responseBinary).Parse();
            ProcessServerResponse(responseDocument);
            _lastResponse = responseDocument;

            return responseDocument;
        }

        public async Task AbortSessionAsync(CancellationToken cancellationToken = default)
        {
            if (IsAborted)
            {
                Log.W("DmSession.AbortSessionAsync: Session already aborted");
                return;
            }

            var syncMlWriter = new SyncMlWriter();
            syncMlWriter.BeginDocument();
            syncMlWriter.WriteSyncHdr(await BuildHeader());
            syncMlWriter.WriteSyncBody(new SyncBody
            {
                Cmds = new Cmd[]
                {
                    new Alert
                    {
                        CmdID = 1,
                        Data = AlertTypes.SESSION_ABORT
                    }
                }
            });
            syncMlWriter.EndDocument();
            try
            {
                await _client.SendWbxmlAsync(ServerUrl, syncMlWriter.GetBytes(), cancellationToken);
                Log.D("DmSession.AbortSessionAsync: Session abort has been sent");
            }
            catch (Exception ex) when (ex is HttpException or System.Net.Http.HttpRequestException or TaskCanceledException)
            {
                Log.W("DmSession.AbortSessionAsync: Failed to send session abort: " + ex.Message);
            }

            IsAborted = true;
        }

        public async Task<FirmwareObject?> RetrieveFirmwareObjectAsync(
            string descriptorUri,
            CancellationToken cancellationToken = default)
        {
            var xml = await _client.GetDownloadDescriptorAsync(descriptorUri, cancellationToken);
            if (string.IsNullOrWhiteSpace(xml))
            {
                return null;
            }

            return ParseDownloadDescriptor(xml, descriptorUri);
        }

        public static FirmwareObject? ParseDownloadDescriptor(string xml, string? descriptorUri = null)
        {
            if (string.IsNullOrWhiteSpace(xml))
            {
                return null;
            }

            var doc = new XmlDocument();
            try
            {
                doc.LoadXml(xml);
            }
            catch (XmlException ex)
            {
                Log.E($"DmSession.ParseDownloadDescriptor: Invalid XML: {ex.Message}");
                return null;
            }

            XmlNode? mediaNode = null;
            foreach (XmlNode node in doc.ChildNodes)
            {
                if (string.Equals(node.LocalName, "media", StringComparison.OrdinalIgnoreCase))
                {
                    mediaNode = node;
                    break;
                }
            }

            mediaNode ??= doc.DocumentElement;
            if (mediaNode == null)
            {
                Log.E("DmSession.ParseDownloadDescriptor: XML node /media not found in server response");
                return null;
            }

            long size = 0;
            string description = "No description included";
            string? summaryDescription = null;
            string? descriptionType = null;
            string? name = null;
            string? vendor = null;
            string? ddVersion = null;
            string? installNotifyUri = null;
            string? uri = null;
            string? installParam = null;

            foreach (XmlNode child in mediaNode.ChildNodes)
            {
                if (child.NodeType != XmlNodeType.Element)
                {
                    continue;
                }

                switch (child.LocalName)
                {
                    case "description":
                        description = StripCdataAndUnescape(child.InnerText);
                        break;
                    case "summaryDescription":
                        summaryDescription = StripCdataAndUnescape(child.InnerText);
                        break;
                    case "descriptionType":
                        descriptionType = child.InnerText?.Trim();
                        break;
                    case "name":
                        name = child.InnerText?.Trim();
                        break;
                    case "vendor":
                        vendor = child.InnerText?.Trim();
                        break;
                    case "DDVersion":
                        ddVersion = child.InnerText?.Trim();
                        break;
                    case "installNotifyURI":
                        installNotifyUri = WebUtility.HtmlDecode(child.InnerText?.Trim() ?? string.Empty);
                        break;
                    case "size":
                        long.TryParse(child.InnerText?.Trim(), out size);
                        break;
                    case "objectURI":
                        uri = WebUtility.HtmlDecode(child.InnerText?.Trim() ?? string.Empty);
                        break;
                    case "installParam":
                        installParam = child.InnerText?.Trim();
                        break;
                }
            }

            if (string.IsNullOrWhiteSpace(uri))
            {
                Log.E("DmSession.ParseDownloadDescriptor: objectURI is missing or empty");
                return null;
            }

            var installParams = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (!string.IsNullOrWhiteSpace(installParam))
            {
                foreach (var param in installParam.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var pair = param.Split('=', 2);
                    if (pair.Length != 2)
                    {
                        Log.W($"DmSession.ParseDownloadDescriptor: Skipping malformed installParam entry '{param}'");
                        continue;
                    }

                    var key = pair[0].Trim();
                    var value = pair[1].Trim();
                    if (!string.IsNullOrEmpty(key))
                    {
                        installParams[key] = value;
                    }
                }
            }

            installParams.TryGetValue("MD5", out var md5);
            installParams.TryGetValue("updateFwV", out var updateVersions);
            installParams.TryGetValue("securityPatchVersion", out var securityPatchVersion);
            installParams.TryGetValue("updateOneUiVersion", out var oneUiVersion);

            FirmwareVersion? fwVersion = null;
            if (!string.IsNullOrWhiteSpace(updateVersions))
            {
                var versions = updateVersions.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (versions.Length > 0)
                {
                    // Canonical Samsung triplet order: AP / CSC / CP
                    var ap = versions[0];
                    var csc = versions.Length > 1 ? versions[1] : null;
                    var cp = versions.Length > 2 ? versions[2] : null;
                    fwVersion = new FirmwareVersion(ap, csc, cp, updateVersions);
                }
            }

            return new FirmwareObject
            {
                Name = string.IsNullOrWhiteSpace(name) ? null : name,
                Vendor = string.IsNullOrWhiteSpace(vendor) ? null : vendor,
                DdVersion = string.IsNullOrWhiteSpace(ddVersion) ? null : ddVersion,
                Description = string.IsNullOrWhiteSpace(description) ? "No description included" : description,
                SummaryDescription = string.IsNullOrWhiteSpace(summaryDescription) ? null : summaryDescription,
                DescriptionType = string.IsNullOrWhiteSpace(descriptionType) ? null : descriptionType,
                Uri = uri,
                DescriptorUri = descriptorUri,
                InstallNotifyUri = string.IsNullOrWhiteSpace(installNotifyUri) ? null : installNotifyUri,
                Size = size,
                Md5 = string.IsNullOrWhiteSpace(md5) ? null : md5,
                SecurityPatchVersion = string.IsNullOrWhiteSpace(securityPatchVersion) ? null : securityPatchVersion,
                OneUiVersion = string.IsNullOrWhiteSpace(oneUiVersion) ? null : oneUiVersion,
                Version = fwVersion,
                InstallParams = installParams,
                RawDescriptorXml = xml
            };
        }

        public Cmd BuildAuthenticationStatus(int cmdId = 1)
        {
            return new Status
            {
                CmdID = cmdId,
                MsgRef = CurrentMessageId - 1,
                CmdRef = 0,
                Cmd = "SyncHdr",
                TargetRef = ClientName,
                SourceRef = ServerUrl.Contains('?')
                    ? ServerUrl.Substring(0, ServerUrl.LastIndexOf("?", StringComparison.Ordinal))
                    : ServerUrl,
                Data = "212"
            };
        }

        private void ProcessServerResponse(SyncDocument document)
        {
            var cmds = SyncMlUtils.FlattenCommands(document.SyncBody?.Cmds);
            foreach (var cmd in cmds)
            {
                if (cmd is Status status)
                {
                    if (status.Chal is { Meta: { NextNonce: { } nextNonce } meta })
                    {
                        if (meta.Type != "syncml:auth-md5" || meta.Format != "b64")
                        {
                            Log.W($"DmSession: Challenge uses unsupported type='{meta.Type}' or format='{meta.Format}'");
                            continue;
                        }

                        _serverNonce = Base64.Decode(nextNonce);
                    }
                }
            }

            IsAborted = SyncMlUtils.HasServerAborted(document.SyncBody?.Cmds);
            if (IsAborted)
            {
                Log.E("The server has aborted the session. No more messages must be sent.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(document.SyncHdr?.RespURI))
            {
                ServerUrl = document.SyncHdr.RespURI;
            }

            CurrentMessageId++;
        }

        private async Task<SyncHdr> BuildHeader()
        {
            Cred? cred = null;
            if (_lastResponse == null || !SyncMlUtils.IsAuthorizationAccepted(_lastResponse.SyncBody?.Cmds))
            {
                cred = new Cred
                {
                    Meta = new Meta
                    {
                        Format = "b64",
                        Type = "syncml:auth-md5"
                    },
                    Data = await GenerateAuthDigest()
                };
            }

            return new SyncHdr
            {
                SessionID = SessionId,
                MsgID = CurrentMessageId,
                Target = new Target
                {
                    LocURI = ServerUrl
                },
                Source = new Source
                {
                    LocURI = ClientName,
                    LocName = ClientName
                },
                Cred = cred,
                Meta = new Meta
                {
                    MaxMsgSize = 10240,
                    MaxObjSize = 1048576
                }
            };
        }

        private async Task<string?> GenerateAuthDigest()
        {
            var nextNonce = NextNonce();
            return await CryptUtils.MakeDigest(AuthTypes.Md5, ClientName, ClientPassword, nextNonce, null);
        }

        private byte[] NextNonce()
        {
            if (CurrentMessageId == 1 || _serverNonce.Length <= 0)
            {
                return Convert.FromBase64String(GenerateFactoryNonce());
            }

            return _serverNonce;
        }

        private static string GenerateFactoryNonce()
        {
            return Base64.Encode(RandomProvider.Random.Next() + "SSNextNonce");
        }

        private static string StripCdataAndUnescape(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return string.Empty;
            }

            var trimmed = raw.Trim();
            trimmed = Regex.Replace(trimmed, @"^<!\[CDATA\[(.*)\]\]>$", "$1", RegexOptions.Singleline).Trim();
            return WebUtility.HtmlDecode(trimmed);
        }
    }
}