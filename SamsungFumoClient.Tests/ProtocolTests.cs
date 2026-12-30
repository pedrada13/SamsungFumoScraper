using System.Net;
using System.Text;
using System.Xml.Linq;
using SamsungFumoClient;
using SamsungFumoClient.Network;
using SamsungFumoClient.Secure;
using SamsungFumoClient.SyncML;
using SamsungFumoClient.SyncML.Commands;
using SamsungFumoClient.SyncML.Elements;
using SamsungFumoClient.SyncML.Enum;
using SamsungFumoClient.Utils;
using Xunit;

namespace SamsungFumoClient.Tests;

public class ProtocolTests
{
    [Fact]
    public async Task DesCrypt_And_ClientPassword_AreDeterministicAndThreadSafe()
    {
        var ids = Enumerable.Range(0, 20)
            .Select(i => $"IMEI:35123456789{i:0000}")
            .ToArray();

        var expected = ids
            .Select(id => CryptUtils.GenerateClientPasswordSync(id, "x6g1q14r75"))
            .ToArray();

        Assert.All(expected, pwd => Assert.False(string.IsNullOrEmpty(pwd)));

        var tasks = ids.Select(id => Task.Run(() =>
            CryptUtils.GenerateClientPasswordSync(id, "x6g1q14r75"))).ToArray();
        var actual = await Task.WhenAll(tasks);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ClientPassword_SupportsTwidPrefix()
    {
        var pwd1 = CryptUtils.GenerateClientPasswordSync("TWID:64037F112233", "x6g1q14r75");
        var pwd2 = CryptUtils.GenerateClientPasswordSync("TWID:64037F112233", "x6g1q14r75");
        Assert.False(string.IsNullOrEmpty(pwd1));
        Assert.Equal(pwd1, pwd2);
    }

    [Fact]
    public void Base64Decode_ToleratesNonCanonicalSamsungNonce()
    {
        var bytes = Base64.Decode("LLLLLL==");
        Assert.NotEmpty(bytes);
        Assert.Equal(4, bytes.Length);
    }

    [Fact]
    public async Task OAuthUtils_UsesSecondsSortedParamsAndDeterministicSignature()
    {
        var header1 = await OAuthUtils.GenerateOAuthHeader(
            "app123",
            "secret456",
            "POST",
            "https://www.ospserver.net/device/fumo/device/",
            "<FumoDeviceVO/>",
            timestamp: 1700000000,
            nonce: "deadbeef01");

        var header2 = await OAuthUtils.GenerateOAuthHeader(
            "app123",
            "secret456",
            "POST",
            "https://www.ospserver.net/device/fumo/device/",
            "<FumoDeviceVO/>",
            timestamp: 1700000000,
            nonce: "deadbeef01");

        Assert.Equal(header1, header2);
        Assert.Contains("oauth_timestamp=1700000000", header1);
        Assert.Contains("oauth_nonce=deadbeef01", header1);
        Assert.Contains("oauth_signature=", header1);

        var idxKey = header1.IndexOf("oauth_consumer_key=", StringComparison.Ordinal);
        var idxNonce = header1.IndexOf("oauth_nonce=", StringComparison.Ordinal);
        var idxSigMethod = header1.IndexOf("oauth_signature_method=", StringComparison.Ordinal);
        var idxTs = header1.IndexOf("oauth_timestamp=", StringComparison.Ordinal);
        var idxVer = header1.IndexOf("oauth_version=", StringComparison.Ordinal);
        Assert.True(idxKey < idxNonce && idxNonce < idxSigMethod && idxSigMethod < idxTs && idxTs < idxVer);

        var liveHeader = await OAuthUtils.GenerateOAuthHeader(
            "app123", "secret456", "POST", "https://www.ospserver.net/device/fumo/device/", "<x/>");
        var tsPart = liveHeader.Split(',').First(p => p.StartsWith("oauth_timestamp=", StringComparison.Ordinal));
        var tsVal = long.Parse(tsPart.Split('=')[1]);
        // Unix seconds are ~10 digits (not 13-digit milliseconds)
        Assert.InRange(tsVal, 1_600_000_000L, 4_000_000_000L);
    }

    [Fact]
    public void Device_AsDevInfNodes_DistinguishesPhoneVsWifiOnlyTablet()
    {
        var phone = new Device
        {
            Model = "SM-S711B",
            CustomerCode = "ZTO",
            DeviceId = "IMEI:490154203237518",
            SerialNumber = "R5CR1234ABC",
            Mcc = "724",
            Mnc = "05",
            CountryIsoCode = "BR",
            AidCode = "ZTO",
            InitialUpdate = true,
            WifiOnly = false
        };

        var phoneMap = phone.AsDevInfNodes().ToDictionary(n => n.path, n => n.value);
        Assert.Equal("724", phoneMap["./DevInfo/Ext/SIMCardMcc"]);
        Assert.Equal("05", phoneMap["./DevInfo/Ext/SIMCardMnc"]);
        Assert.Equal("724", phoneMap["./DevInfo/Ext/TelephonyMcc"]);
        Assert.Equal("05", phoneMap["./DevInfo/Ext/TelephonyMnc"]);
        Assert.Equal("1", phoneMap["./DevInfo/Ext/ModemZeroBilling"]);
        Assert.Equal("BR", phoneMap["./DevInfo/Ext/CountryISOCode"]);
        Assert.Equal("ZTO", phoneMap["./DevInfo/Ext/AidCode"]);
        Assert.Equal("1", phoneMap["./DevInfo/Ext/InitialUpdate"]);
        Assert.Equal(DeviceUtils.DefaultFotaVersion, phoneMap["./DevInfo/Ext/FotaClientVer"]);

        var tablet = new Device
        {
            Model = "SM-X710",
            CustomerCode = "ZTO",
            DeviceId = "SN:R52W1234ABC",
            SerialNumber = "R52W1234ABC",
            Mcc = "724",
            Mnc = "05",
            WifiOnly = true
        };

        var tabletMap = tablet.AsDevInfNodes().ToDictionary(n => n.path, n => n.value);
        Assert.False(tabletMap.ContainsKey("./DevInfo/Ext/SIMCardMcc"));
        Assert.False(tabletMap.ContainsKey("./DevInfo/Ext/SIMCardMnc"));
        Assert.True(tabletMap.ContainsKey("./DevInfo/Ext/TelephonyMcc"));
    }

    [Fact]
    public void BuildFumoRegisterXml_EscapesAndIncludesOptionalSakAndFlags()
    {
        var device = new Device
        {
            Model = "SM-S711B",
            DeviceName = "Galaxy & Test",
            CustomerCode = "ZTO",
            DeviceId = "IMEI:490154203237518",
            SerialNumber = "R5CR1234ABC",
            FirmwareVersion = "S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6",
            Mcc = "724",
            Mnc = "05",
            AuthenticateType = "1",
            AppCert = "APP==",
            SakCert = "SAK==",
            RootCert = "ROOT==",
            LduFlag = true,
            AidCode = "ZTO"
        };

        var xml = OspHttpClient.BuildFumoRegisterXml(device);
        var doc = XDocument.Parse(xml);
        Assert.Equal("FumoDeviceVO", doc.Root?.Name.LocalName);
        Assert.Equal("Galaxy & Test", doc.Root?.Element("deviceName")?.Value);
        Assert.Equal("1", doc.Root?.Element("authenticateType")?.Value);
        Assert.Equal("APP==", doc.Root?.Element("appCert")?.Value);
        Assert.Equal("SAK==", doc.Root?.Element("sakCert")?.Value);
        Assert.Equal("ROOT==", doc.Root?.Element("rootCert")?.Value);
        Assert.Equal("LDU", doc.Root?.Element("lduFlag")?.Value);
        Assert.Equal("ZTO", doc.Root?.Element("aidCode")?.Value);
        Assert.Equal("05", doc.Root?.Element("mobileNetworkCode")?.Value);
    }

    [Fact]
    public async Task SendFumoRegisterDetailedAsync_Handles200_406Sak_And400Error()
    {
        var device = new Device
        {
            Model = "SM-S711B",
            CustomerCode = "ZTO",
            DeviceId = "IMEI:490154203237518",
            SerialNumber = "R5CR1234ABC",
            FirmwareVersion = "S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6"
        };

        var okClient = new OspHttpClient(new MockHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<ok/>") }));
        var okResult = await okClient.SendFumoRegisterDetailedAsync(device);
        Assert.Equal(RegistrationOutcome.Registered, okResult.Outcome);
        Assert.Equal(200, okResult.HttpStatusCode);

        var sakClient = new OspHttpClient(new MockHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotAcceptable)
            {
                Content = new StringContent("<error><code>FUD_3062</code><message>Requested model has to certify using SAK</message></error>")
            }));
        var sakResult = await sakClient.SendFumoRegisterDetailedAsync(device);
        Assert.Equal(RegistrationOutcome.SakRequiredContinue, sakResult.Outcome);
        Assert.Equal(406, sakResult.HttpStatusCode);
        Assert.Equal("FUD_3062", sakResult.ErrorCode);

        var errClient = new OspHttpClient(new MockHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.BadRequest)
            {
                Content = new StringContent("<error><code>FUD_1001</code><message>Invalid model</message></error>")
            }));
        var errResult = await errClient.SendFumoRegisterDetailedAsync(device);
        Assert.Equal(RegistrationOutcome.Failed, errResult.Outcome);
        Assert.Equal("FUD_1001", errResult.ErrorCode);
        Assert.Equal("Invalid model", errResult.ErrorMessage);
    }

    [Fact]
    public void SyncMl_RoundTrip_ParsesResultsAddDeleteAndPkgUrl()
    {
        var writer = new SyncMlWriter();
        writer.BeginDocument();
        writer.WriteSyncHdr(new SyncHdr
        {
            SessionID = "1A",
            MsgID = 2,
            Target = new Target { LocURI = "IMEI:490154203237518" },
            Source = new Source { LocURI = "https://dms.ospserver.net/v1/device/magicsync/mdm" },
            Meta = new Meta { MaxMsgSize = 10240, MaxObjSize = 1048576 }
        });
        writer.WriteSyncBody(new SyncBody
        {
            Cmds = new Cmd[]
            {
                new Status { CmdID = 1, MsgRef = 1, CmdRef = 0, Cmd = "SyncHdr", Data = "212" },
                new Results
                {
                    CmdID = 2,
                    MsgRef = 1,
                    CmdRef = 2,
                    Item = new[]
                    {
                        new Item
                        {
                            Source = new Source { LocURI = "./DevDetail/FwV" },
                            Data = new PcData { Data = "TEST" }
                        }
                    }
                },
                new Add
                {
                    CmdID = 3,
                    Item = new[]
                    {
                        new Item
                        {
                            Target = new Target { LocURI = "./FUMO/Ext/SvcState" },
                            Data = new PcData { Data = "260" }
                        }
                    }
                },
                new Delete
                {
                    CmdID = 4,
                    Item = new[] { new Item { Target = new Target { LocURI = "./Temp/Node" } } }
                },
                new Replace
                {
                    CmdID = 5,
                    Item = new[]
                    {
                        new Item
                        {
                            Target = new Target { LocURI = "./FUMO/DownloadAndUpdate/PkgURL" },
                            Data = new PcData { Data = "https://fota-cloud-dn.ospserver.net/dd.xml?a=1&amp;b=2" }
                        }
                    }
                }
            }
        });
        writer.EndDocument();

        var parsed = new SyncMlParser(writer.GetBytes()).Parse();
        Assert.NotNull(parsed.SyncBody?.Cmds);
        Assert.Contains(parsed.SyncBody!.Cmds!, c => c is Results);
        Assert.Contains(parsed.SyncBody!.Cmds!, c => c is Add);
        Assert.Contains(parsed.SyncBody!.Cmds!, c => c is Delete);
        Assert.Equal(260, SyncMlUtils.ExtractSvcState(parsed.SyncBody!.Cmds));
        Assert.Equal("https://fota-cloud-dn.ospserver.net/dd.xml?a=1&b=2", SyncMlUtils.FindFirmwareUpdateUri(parsed));

        var responses = SyncMlUtils.BuildSuccessResponses(parsed, new[] { ("Exec", "202") });
        Assert.True(responses.Length >= 2);
    }

    [Fact]
    public void ParseDownloadDescriptor_Handles64BitSizeAndApCscCpOrder()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8"?>
            <media xmlns="http://www.openmobilealliance.org/xmlns/dd">
                <DDVersion>1.0</DDVersion>
                <name>SM-S711B Update</name>
                <vendor>Samsung</vendor>
                <size>3688209295</size>
                <objectURI>http://fota-secure-dn.ospserver.net/firmware/ZTO/SM-S711B/nspx/demo.bin?px-time=69baa7ba&amp;px-hash=abc</objectURI>
                <installParam>MD5=0123456789abcdef0123456789abcdef;updateFwV=S711BXXUEGZC9/S711BOWOEGZC9/S711BXXUEGZC9;securityPatchVersion=2026-03-05;updateOneUiVersion=8.5</installParam>
                <description><![CDATA[Atualização de segurança &amp; estabilidade]]></description>
                <summaryDescription>Patch mensal</summaryDescription>
            </media>
            """;

        var fw = DmSession.ParseDownloadDescriptor(xml, "https://example.ospserver.net/dd.xml");
        Assert.NotNull(fw);
        Assert.Equal(3688209295L, fw!.Size);
        Assert.Equal("http://fota-secure-dn.ospserver.net/firmware/ZTO/SM-S711B/nspx/demo.bin?px-time=69baa7ba&px-hash=abc", fw.Uri);
        Assert.Equal("S711BXXUEGZC9", fw.Version?.ApplicationProcessor);
        Assert.Equal("S711BOWOEGZC9", fw.Version?.ConsumerSoftwareCustomization);
        Assert.Equal("S711BXXUEGZC9", fw.Version?.CoreProcessor);
        Assert.Equal("0123456789abcdef0123456789abcdef", fw.Md5);
        Assert.Equal("2026-03-05", fw.SecurityPatchVersion);
        Assert.Equal("8.5", fw.OneUiVersion);
        Assert.Equal("Atualização de segurança & estabilidade", fw.Description);
        Assert.Equal("Patch mensal", fw.SummaryDescription);
    }

    [Fact]
    public void ParseVersionXml_ParsesLatestOs64BitSizesAndSortsByRcount()
    {
        const string xml = """
            <?xml version="1.0" encoding="UTF-8" ?>
            <versioninfo>
                <firmware>
                    <model>SM-S711B</model>
                    <cc>ZTO</cc>
                    <version>
                        <latest o="16">S711BXXSLGZL2/S711BOWOLGZL2/S711BXXSLGZL2</latest>
                        <upgrade>
                            <value rcount='6' fwsize='4518370218'>S711BXXS6DYBH/S711BOWO6DYBH/S711BXXS6DYBH</value>
                            <value rcount='1' fwsize='399951946'>S711BXXSJGZI4/S711BOWOJGZI4/S711BXXSJGZI4</value>
                            <value rcount='1' fwsize='376324422'>S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6</value>
                        </upgrade>
                    </version>
                </firmware>
            </versioninfo>
            """;

        var info = PollingHttpClient.ParseVersionXml(xml);
        Assert.Equal("SM-S711B", info.Model);
        Assert.Equal("ZTO", info.CustomerCode);
        Assert.Equal("16", info.LatestOsVersion);
        Assert.Equal("S711BXXSLGZL2/S711BOWOLGZL2/S711BXXSLGZL2", info.LatestVersion);
        Assert.Equal(3, info.UpgradePaths.Count);
        Assert.Equal("S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6", info.UpgradePaths[0].FirmwareVersion);
        Assert.Equal(1, info.UpgradePaths[0].RebootCount);
        Assert.Equal(4518370218L, info.UpgradePaths[2].FirmwareSize);
    }

    [Fact]
    public void DeviceUtils_ValidatesImeiLuhnAndNormalizesTriplet()
    {
        Assert.True(DeviceUtils.IsValidImeiLuhn("490154203237518"));
        Assert.True(DeviceUtils.IsValidImeiLuhn("IMEI:490154203237518"));
        Assert.False(DeviceUtils.IsValidImeiLuhn("490154203237519"));
        Assert.False(DeviceUtils.IsValidImeiLuhn("12345"));

        Assert.Equal("A/B/C", DeviceUtils.NormalizeFirmwareTriplet(" A / B / C / "));
        Assert.Equal("IMEI:490154203237518", DeviceUtils.NormalizeDeviceId("490154203237518"));
        Assert.Equal("SN:R52W1234ABC", DeviceUtils.NormalizeDeviceId("sn:R52W1234ABC"));
        Assert.Equal("3.43 GB", DeviceUtils.FormatBytes(3688209295L));
    }

    [Fact]
    public async Task FumoWorkflow_EndToEndMock_HandlesSak406_NonCanonicalNonce_AndReturnsFirmware()
    {
        var dmStep = 0;
        var handler = new MockHandler(req =>
        {
            var url = req.RequestUri!.ToString();

            if (url.Contains("/device/fumo/device/", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.NotAcceptable)
                {
                    Content = new StringContent("<error><code>FUD_3062</code><message>Requested model has to certify using SAK</message></error>")
                };
            }

            if (url.Contains("/v1/device/magicsync/mdm", StringComparison.Ordinal))
            {
                dmStep++;
                var bytes = dmStep switch
                {
                    1 => BuildServerChallengeWbxml("LLLLLL=="),
                    2 => BuildServerAuthAcceptedGetFwV(),
                    3 => BuildServerPkgUrlReplace("http://fota-cloud-dn.ospserver.net/firmware/ZTO/SM-S711B/dd.xml"),
                    _ => BuildServerAbortOrAck()
                };
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes)
                };
            }

            if (url.EndsWith("/dd.xml", StringComparison.Ordinal))
            {
                const string dd = """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <media>
                        <size>376324422</size>
                        <objectURI>http://fota-secure-dn.ospserver.net/firmware/ZTO/SM-S711B/nspx/test.bin?px-time=1&amp;px-hash=2</objectURI>
                        <installParam>MD5=abcdef0123456789abcdef0123456789;updateFwV=S711BXXSLGZL2/S711BOWOLGZL2/S711BXXSLGZL2;securityPatchVersion=2026-12-05;updateOneUiVersion=8.5</installParam>
                        <description>Patch de Dezembro</description>
                    </media>
                    """;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(dd, Encoding.UTF8, "application/vnd.oma.dd+xml")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });

        var options = new FumoWorkflowOptions
        {
            Device = new Device
            {
                Model = "SM-S711B",
                CustomerCode = "ZTO",
                DeviceId = "IMEI:490154203237518",
                SerialNumber = "R5CR1234ABC",
                FirmwareVersion = "S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6"
            }
        };

        var result = await FumoWorkflow.ExecuteAsync(options, ospHttpClient: new OspHttpClient(handler));

        Assert.True(result.Success, result.Message);
        Assert.Equal(FumoOutcome.Found, result.Outcome);
        Assert.Equal(RegistrationOutcome.SakRequiredContinue, result.Registration?.Outcome);
        Assert.NotNull(result.Firmware);
        Assert.Equal(376324422L, result.Firmware!.Size);
        Assert.Equal("S711BXXSLGZL2", result.Firmware.Version?.ApplicationProcessor);
        Assert.Equal("8.5", result.Firmware.OneUiVersion);
        Assert.Equal("2026-12-05", result.Firmware.SecurityPatchVersion);
        Assert.Equal("http://fota-secure-dn.ospserver.net/firmware/ZTO/SM-S711B/nspx/test.bin?px-time=1&px-hash=2", result.Firmware.Uri);
    }

    private static byte[] BuildServerChallengeWbxml(string nonceB64)
    {
        var w = new SyncMlWriter();
        w.BeginDocument();
        w.WriteSyncHdr(new SyncHdr
        {
            SessionID = "1A",
            MsgID = 1,
            Target = new Target { LocURI = "IMEI:490154203237518" },
            Source = new Source { LocURI = "https://dms.ospserver.net/v1/device/magicsync/mdm" }
        });
        w.WriteSyncBody(new SyncBody
        {
            Cmds = new Cmd[]
            {
                new Status
                {
                    CmdID = 1,
                    MsgRef = 1,
                    CmdRef = 0,
                    Cmd = "SyncHdr",
                    Data = "407",
                    Chal = new Chal
                    {
                        Meta = new Meta
                        {
                            Format = "b64",
                            Type = "syncml:auth-md5",
                            NextNonce = nonceB64
                        }
                    }
                }
            }
        });
        w.EndDocument();
        return w.GetBytes();
    }

    private static byte[] BuildServerAuthAcceptedGetFwV()
    {
        var w = new SyncMlWriter();
        w.BeginDocument();
        w.WriteSyncHdr(new SyncHdr
        {
            SessionID = "1A",
            MsgID = 2,
            Target = new Target { LocURI = "IMEI:490154203237518" },
            Source = new Source { LocURI = "https://dms.ospserver.net/v1/device/magicsync/mdm" }
        });
        w.WriteSyncBody(new SyncBody
        {
            Cmds = new Cmd[]
            {
                new Status { CmdID = 1, MsgRef = 2, CmdRef = 0, Cmd = "SyncHdr", Data = "212" },
                new Get
                {
                    CmdID = 2,
                    Item = new[]
                    {
                        new Item { Target = new Target { LocURI = "./DevDetail/FwV" } }
                    }
                }
            }
        });
        w.EndDocument();
        return w.GetBytes();
    }

    private static byte[] BuildServerPkgUrlReplace(string descriptorUri)
    {
        var w = new SyncMlWriter();
        w.BeginDocument();
        w.WriteSyncHdr(new SyncHdr
        {
            SessionID = "1A",
            MsgID = 3,
            Target = new Target { LocURI = "IMEI:490154203237518" },
            Source = new Source { LocURI = "https://dms.ospserver.net/v1/device/magicsync/mdm" }
        });
        w.WriteSyncBody(new SyncBody
        {
            Cmds = new Cmd[]
            {
                new Replace
                {
                    CmdID = 1,
                    Item = new[]
                    {
                        new Item
                        {
                            Target = new Target { LocURI = "./FUMO/DownloadAndUpdate/PkgURL" },
                            Data = new PcData { Data = descriptorUri }
                        }
                    }
                },
                new Exec
                {
                    CmdID = 2,
                    Item = new[]
                    {
                        new Item { Target = new Target { LocURI = "./FUMO/DownloadAndUpdate" } }
                    }
                }
            }
        });
        w.EndDocument();
        return w.GetBytes();
    }

    private static byte[] BuildServerAbortOrAck()
    {
        var w = new SyncMlWriter();
        w.BeginDocument();
        w.WriteSyncHdr(new SyncHdr
        {
            SessionID = "1A",
            MsgID = 4,
            Target = new Target { LocURI = "IMEI:490154203237518" },
            Source = new Source { LocURI = "https://dms.ospserver.net/v1/device/magicsync/mdm" }
        });
        w.WriteSyncBody(new SyncBody
        {
            Cmds = new Cmd[]
            {
                new Status { CmdID = 1, MsgRef = 3, CmdRef = 0, Cmd = "SyncHdr", Data = "200" }
            }
        });
        w.EndDocument();
        return w.GetBytes();
    }

    private sealed class MockHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(responder(request));
        }
    }
}
