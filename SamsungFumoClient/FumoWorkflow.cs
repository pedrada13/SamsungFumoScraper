using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using SamsungFumoClient.Exceptions;
using SamsungFumoClient.Network;
using SamsungFumoClient.SyncML;
using SamsungFumoClient.SyncML.Commands;
using SamsungFumoClient.SyncML.Elements;
using SamsungFumoClient.SyncML.Enum;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient
{
    public static class FumoWorkflow
    {
        public const string DeviceRequestAlertType = "org.openmobilealliance.dm.firmwareupdate.devicerequest";
        public const string UserRequestAlertType = "org.openmobilealliance.dm.firmwareupdate.userrequest";

        public static async Task<FumoWorkflowResult> ExecuteAsync(
            FumoWorkflowOptions options,
            IProgress<FumoProgressUpdate>? progress = null,
            OspHttpClient? ospHttpClient = null,
            HttpClient? pollingHttpClient = null,
            CancellationToken cancellationToken = default)
        {
            var logs = new List<FumoLogEntry>();
            var device = options.Device;
            var client = ospHttpClient ?? new OspHttpClient();
            client.Device = device;

            void AddLog(int step, string stepTitle, Log.Severity severity, string stage, string message)
            {
                var entry = new FumoLogEntry(DateTimeOffset.UtcNow, severity, stage, message);
                logs.Add(entry);
                progress?.Report(new FumoProgressUpdate(step, stepTitle, entry));
            }

            RegistrationResult? regResult = null;
            int? lastSvcState = null;

            try
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Stage 1: Resolve firmware version if missing
                const string stage1Title = "Verificando firmware base";
                progress?.Report(new FumoProgressUpdate(1, stage1Title));
                if (!device.IsFirmwareVersionSet)
                {
                    AddLog(1, stage1Title, Log.Severity.INF, "Polling",
                        $"Firmware atual não informado; consultando version.xml para {device.Model} ({device.CustomerCode})...");
                    try
                    {
                        var versionInfo = await PollingHttpClient.FetchVersionInfoAsync(
                            device.Model, device.CustomerCode, cancellationToken, pollingHttpClient);
                        var candidate = versionInfo.UpgradePaths
                            .FirstOrDefault(u => u.RebootCount == 1)
                            ?? versionInfo.UpgradePaths.FirstOrDefault();

                        if (candidate == null)
                        {
                            AddLog(1, stage1Title, Log.Severity.ERR, "Polling",
                                "Nenhum caminho de upgrade encontrado no version.xml.");
                            return new FumoWorkflowResult(
                                false,
                                FumoOutcome.NoSuitableFirmware_220,
                                "Nenhuma versão base de upgrade encontrada no version.xml. Informe manualmente o firmware atual (AP/CSC/CP).",
                                null,
                                null,
                                null,
                                null,
                                logs);
                        }

                        device = CloneDeviceWithFirmware(device, candidate.FirmwareVersion);
                        client.Device = device;
                        AddLog(1, stage1Title, Log.Severity.INF, "Polling",
                            $"Firmware base selecionado automaticamente: {candidate.FirmwareVersion}" +
                            (candidate.RebootCount.HasValue ? $" (rcount={candidate.RebootCount.Value})" : string.Empty));
                    }
                    catch (Exception ex) when (ex is HttpException or HttpRequestException or System.Xml.XmlException)
                    {
                        AddLog(1, stage1Title, Log.Severity.ERR, "Polling",
                            $"Falha ao consultar version.xml: {ex.Message}");
                        return new FumoWorkflowResult(
                            false,
                            FumoOutcome.NetworkError,
                            $"Não foi possível resolver o firmware base via version.xml: {ex.Message}. Informe AP/CSC/CP manualmente.",
                            null,
                            null,
                            null,
                            null,
                            logs);
                    }
                }
                else
                {
                    var normalizedFw = DeviceUtils.NormalizeFirmwareTriplet(device.FirmwareVersion!);
                    device = CloneDeviceWithFirmware(device, normalizedFw);
                    client.Device = device;
                    AddLog(1, stage1Title, Log.Severity.INF, "Setup",
                        $"Modelo={device.Model} | CSC={device.CustomerCode} | Firmware base={normalizedFw}");
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Stage 2: OSP Device Registration
                const string stage2Title = "Registro OSP FUMO";
                progress?.Report(new FumoProgressUpdate(2, stage2Title));
                var session = new DmSession(
                    device,
                    register: !options.SkipRegistration,
                    serverUrl: options.DmServerUrl,
                    httpClient: client,
                    onLog: entry =>
                    {
                        logs.Add(entry);
                        progress?.Report(new FumoProgressUpdate(3, "Autenticação OMA-DM SyncML", entry));
                    });

                if (options.SkipRegistration)
                {
                    regResult = new RegistrationResult(RegistrationOutcome.Skipped, 0);
                    AddLog(2, stage2Title, Log.Severity.INF, "Registro",
                        "Registro OSP ignorado conforme configurado (modo dispositivo já registrado).");
                }
                else
                {
                    AddLog(2, stage2Title, Log.Severity.INF, "Registro",
                        $"Enviando FumoDeviceVO para {options.RegisterUrl} (DeviceId={device.DeviceId}, Serial={device.SerialNumber}, AuthType={device.AuthenticateType})...");
                    regResult = await session.SendFumoRegisterDetailedAsync(options.RegisterUrl, cancellationToken);
                    switch (regResult.Outcome)
                    {
                        case RegistrationOutcome.Registered:
                            AddLog(2, stage2Title, Log.Severity.INF, "Registro",
                                $"Registro aceito pela Samsung (HTTP {regResult.HttpStatusCode}).");
                            break;
                        case RegistrationOutcome.SakRequiredContinue:
                            AddLog(2, stage2Title, Log.Severity.WRN, "Registro",
                                $"Servidor respondeu HTTP {regResult.HttpStatusCode} ({regResult.ErrorCode}: {regResult.ErrorMessage}). " +
                                "Isso indica exigência de atestação SAK para novos registros. Prosseguindo para a sessão SyncML DM com os dados fornecidos...");
                            break;
                        case RegistrationOutcome.Failed:
                            AddLog(2, stage2Title, Log.Severity.WRN, "Registro",
                                $"Registro retornou HTTP {regResult.HttpStatusCode} ({regResult.ErrorCode ?? "sem código"}: {regResult.ErrorMessage ?? "erro desconhecido"}). " +
                                "Tentando prosseguir para SyncML DM (caso o dispositivo já esteja registrado)...");
                            break;
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();

                // Stage 3: OMA-DM SyncML Authentication
                const string stage3Title = "Autenticação OMA-DM SyncML";
                progress?.Report(new FumoProgressUpdate(3, stage3Title));

                var alertType = options.AlertInitType == 1 ? UserRequestAlertType : DeviceRequestAlertType;
                var initialBody = new SyncBody
                {
                    Cmds = new Cmd[]
                    {
                        new Alert
                        {
                            CmdID = 1,
                            Data = AlertTypes.CLIENT_INITIATED_MGMT
                        },
                        new Replace
                        {
                            CmdID = 2,
                            Item = SyncMlUtils.BuildItemList(session.Device.AsDevInfNodes())
                        },
                        new Alert
                        {
                            CmdID = 3,
                            Data = AlertTypes.GENERIC,
                            Item = new[]
                            {
                                new Item
                                {
                                    Source = new Source { LocURI = "./FUMO/DownloadAndUpdate" },
                                    Meta = new Meta
                                    {
                                        Format = "chr",
                                        Type = alertType
                                    },
                                    Data = new PcData { Data = "0" }
                                }
                            }
                        }
                    }
                };

                SyncDocument? currentDoc = null;
                var maxAuth = Math.Max(1, options.MaxAuthAttempts);
                for (var attempt = 1; attempt <= maxAuth; attempt++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    AddLog(3, stage3Title, Log.Severity.INF, "Auth",
                        $"Tentativa de autenticação SyncML {attempt}/{maxAuth}...");

                    try
                    {
                        currentDoc = await session.SendAsync(initialBody, cancellationToken);
                    }
                    catch (HttpException ex)
                    {
                        AddLog(3, stage3Title, Log.Severity.ERR, "Auth",
                            $"Servidor retornou erro HTTP {ex.ErrorCode} durante autenticação.");
                        if (attempt == maxAuth)
                        {
                            return new FumoWorkflowResult(
                                false,
                                FumoOutcome.AuthFailed,
                                $"Falha na autenticação OMA-DM (HTTP {ex.ErrorCode}). Verifique se o IMEI/DeviceId e o Serial pertencem a um dispositivo registrado.",
                                regResult,
                                lastSvcState,
                                null,
                                device.FirmwareVersion,
                                logs);
                        }

                        continue;
                    }

                    if (options.IncludeRawSyncMlTrace)
                    {
                        AddLog(3, stage3Title, Log.Severity.VRB, "SyncML",
                            $"Resposta contém {currentDoc.SyncBody?.Cmds?.Length ?? 0} comando(s). RespURI={currentDoc.SyncHdr?.RespURI ?? "(inalterado)"}");
                    }

                    if (session.IsAborted)
                    {
                        AddLog(3, stage3Title, Log.Severity.ERR, "Auth",
                            "Servidor encerrou a sessão (Alert 1223 SESSION_ABORT).");
                        return new FumoWorkflowResult(
                            false,
                            FumoOutcome.SessionAborted,
                            regResult?.Outcome == RegistrationOutcome.SakRequiredContinue
                                ? "A sessão foi abortada pelo servidor Samsung após aviso SAK (HTTP 406 / FUD_3062). Modelos recentes podem exigir certificado SAK de hardware para novos registros."
                                : "O servidor Samsung abortou a sessão durante a autenticação. Verifique IMEI, número de série, modelo e CSC.",
                            regResult,
                            lastSvcState,
                            null,
                            device.FirmwareVersion,
                            logs);
                    }

                    if (SyncMlUtils.IsAuthorizationAccepted(currentDoc.SyncBody?.Cmds))
                    {
                        AddLog(3, stage3Title, Log.Severity.INF, "Auth",
                            "Autenticação OMA-DM aceita pelo servidor (Status 200/212).");
                        break;
                    }

                    AddLog(3, stage3Title, Log.Severity.DBG, "Auth",
                        "Desafio MD5 recebido; resolvendo nonce e reenviando credencial...");
                }

                if (currentDoc == null || !SyncMlUtils.IsAuthorizationAccepted(currentDoc.SyncBody?.Cmds))
                {
                    AddLog(3, stage3Title, Log.Severity.ERR, "Auth",
                        $"Autenticação não aceita após {maxAuth} tentativas.");
                    var message = regResult?.Outcome == RegistrationOutcome.Failed
                        ? $"Autenticação OMA-DM falhou após registro rejeitado (HTTP {regResult.HttpStatusCode} / {regResult.ErrorCode ?? "sem código"})."
                        : "Não foi possível autenticar na sessão OMA-DM. Verifique se o IMEI/DeviceId está correto e registrado na Samsung.";
                    return new FumoWorkflowResult(
                        false,
                        FumoOutcome.AuthFailed,
                        message,
                        regResult,
                        lastSvcState,
                        null,
                        device.FirmwareVersion,
                        logs);
                }

                // Stage 4: Multi-step FUMO negotiation loop
                const string stage4Title = "Negociação FUMO (PkgURL)";
                progress?.Report(new FumoProgressUpdate(4, stage4Title));

                var allDeviceNodes = ArrayUtils.ConcatArray(
                    session.Device.AsDevInfNodes(),
                    await session.Device.AsDevDetailNodes(device.FirmwareVersion, cancellationToken));

                string? descriptorUri = null;
                var maxSteps = Math.Max(1, options.MaxSyncSteps);
                for (var step = 1; step <= maxSteps; step++)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    var svcState = SyncMlUtils.ExtractSvcState(currentDoc.SyncBody?.Cmds);
                    if (svcState >= 0)
                    {
                        lastSvcState = svcState;
                        AddLog(4, stage4Title, Log.Severity.INF, "FUMO",
                            $"Estado do serviço FUMO (./FUMO/Ext/SvcState): {svcState}");
                    }

                    if (svcState == 260)
                    {
                        await session.AbortSessionAsync(cancellationToken);
                        return new FumoWorkflowResult(
                            false,
                            FumoOutcome.UpToDate_260,
                            "SvcState 260: Não há atualização OTA disponível para este modelo/CSC/firmware atual (dispositivo já está na versão mais recente ou liberação ainda não atingiu sua região).",
                            regResult,
                            svcState,
                            null,
                            device.FirmwareVersion,
                            logs);
                    }

                    if (svcState == 220)
                    {
                        await session.AbortSessionAsync(cancellationToken);
                        return new FumoWorkflowResult(
                            false,
                            FumoOutcome.NoSuitableFirmware_220,
                            "SvcState 220: Nenhum caminho de delta OTA encontrado para o firmware base informado. Confira o version.xml para ver quais builds possuem atualização direta.",
                            regResult,
                            svcState,
                            null,
                            device.FirmwareVersion,
                            logs);
                    }

                    descriptorUri = SyncMlUtils.FindFirmwareUpdateUri(currentDoc);
                    if (!string.IsNullOrWhiteSpace(descriptorUri))
                    {
                        AddLog(4, stage4Title, Log.Severity.INF, "FUMO",
                            $"PkgURL recebido: {descriptorUri}");
                        break;
                    }

                    if (session.IsAborted)
                    {
                        return new FumoWorkflowResult(
                            false,
                            FumoOutcome.SessionAborted,
                            "O servidor encerrou a sessão antes de enviar o PkgURL.",
                            regResult,
                            lastSvcState,
                            null,
                            device.FirmwareVersion,
                            logs);
                    }

                    var flatCmds = SyncMlUtils.FlattenCommands(currentDoc.SyncBody?.Cmds);
                    var hasActionable = flatCmds.Any(c => c is Get or Replace or Add or Delete or Exec or Atomic or Sequence);
                    if (!hasActionable)
                    {
                        AddLog(4, stage4Title, Log.Severity.WRN, "FUMO",
                            "Servidor não enviou mais comandos nem PkgURL.");
                        break;
                    }

                    var replyCmds = new List<Cmd>();
                    if (step == 1)
                    {
                        replyCmds.Add(session.BuildAuthenticationStatus(1));
                    }

                    var nextCmdId = replyCmds.Count + 1;
                    var getResults = SyncMlUtils.BuildGetResults(currentDoc, allDeviceNodes, nextCmdId);
                    replyCmds.AddRange(getResults);
                    nextCmdId += getResults.Length;

                    var nonGetDoc = new SyncDocument
                    {
                        SyncHdr = currentDoc.SyncHdr,
                        SyncBody = new SyncBody
                        {
                            Cmds = (currentDoc.SyncBody?.Cmds ?? Array.Empty<Cmd>())
                                .Where(c => c is not Get)
                                .ToArray()
                        }
                    };

                    var statusReplies = SyncMlUtils.BuildSuccessResponses(
                        nonGetDoc,
                        new[] { ("Exec", "202") },
                        nextCmdId);
                    replyCmds.AddRange(statusReplies);

                    if (replyCmds.Count == 0)
                    {
                        break;
                    }

                    AddLog(4, stage4Title, Log.Severity.INF, "FUMO",
                        $"Passo {step}/{maxSteps}: respondendo {getResults.Length / 2} GET(s) e {statusReplies.Length} confirmação(ões)...");

                    currentDoc = await session.SendAsync(new SyncBody { Cmds = replyCmds.ToArray() }, cancellationToken);
                }

                if (string.IsNullOrWhiteSpace(descriptorUri))
                {
                    await session.AbortSessionAsync(cancellationToken);
                    var outcome = lastSvcState >= 0 ? FumoOutcome.NoPackageUrl : FumoOutcome.NoPackageUrl;
                    return new FumoWorkflowResult(
                        false,
                        outcome,
                        lastSvcState >= 0
                            ? $"Servidor respondeu SvcState={lastSvcState}, mas não retornou um link PkgURL."
                            : "O servidor concluiu a sessão sem fornecer o link do Download Descriptor (PkgURL).",
                        regResult,
                        lastSvcState,
                        null,
                        device.FirmwareVersion,
                        logs);
                }

                // Acknowledge final Replace/Exec if present (best-effort)
                try
                {
                    var acks = SyncMlUtils.BuildSuccessResponses(currentDoc, new[] { ("Exec", "202") }, 1);
                    if (acks.Length > 0 && !session.IsAborted)
                    {
                        await session.SendAsync(new SyncBody { Cmds = acks }, cancellationToken);
                    }
                }
                catch (Exception ex) when (ex is HttpException or HttpRequestException)
                {
                    AddLog(4, stage4Title, Log.Severity.DBG, "FUMO",
                        $"Confirmação final opcional ignorada: {ex.Message}");
                }

                // Stage 5: Fetch & parse Download Descriptor XML
                const string stage5Title = "Obtendo Download Descriptor XML";
                progress?.Report(new FumoProgressUpdate(5, stage5Title));
                AddLog(5, stage5Title, Log.Severity.INF, "Descriptor",
                    "Baixando metadados OMA DD+XML da Samsung...");

                var firmware = await session.RetrieveFirmwareObjectAsync(descriptorUri, cancellationToken);
                await session.AbortSessionAsync(cancellationToken);

                if (firmware == null)
                {
                    AddLog(5, stage5Title, Log.Severity.ERR, "Descriptor",
                        "Não foi possível baixar ou interpretar o XML do Download Descriptor.");
                    return new FumoWorkflowResult(
                        false,
                        FumoOutcome.DescriptorFailed,
                        "O link PkgURL foi obtido, mas o Download Descriptor XML estava inválido, expirado ou inacessível.",
                        regResult,
                        lastSvcState,
                        null,
                        device.FirmwareVersion,
                        logs);
                }

                AddLog(5, stage5Title, Log.Severity.INF, "Concluído",
                    $"OTA encontrada! {firmware.Version?.RawVersion ?? "versão desconhecida"} ({DeviceUtils.FormatBytes(firmware.Size)})");

                return new FumoWorkflowResult(
                    true,
                    FumoOutcome.Found,
                    $"Pacote OTA delta localizado com sucesso: {firmware.Version?.RawVersion ?? firmware.Name ?? "update.bin"}.",
                    regResult,
                    lastSvcState,
                    firmware,
                    device.FirmwareVersion,
                    logs);
            }
            catch (OperationCanceledException)
            {
                AddLog(0, "Cancelado", Log.Severity.WRN, "Workflow", "Operação cancelada pelo usuário.");
                return new FumoWorkflowResult(
                    false,
                    FumoOutcome.Cancelled,
                    "Consulta cancelada pelo usuário.",
                    regResult,
                    lastSvcState,
                    null,
                    device.FirmwareVersion,
                    logs);
            }
            catch (Exception ex) when (ex is HttpException or HttpRequestException or SyncMlParseException or TransactionAbortedException)
            {
                AddLog(0, "Erro", Log.Severity.ERR, "Workflow", $"Erro de comunicação/protocolo: {ex.Message}");
                return new FumoWorkflowResult(
                    false,
                    FumoOutcome.NetworkError,
                    $"Erro durante a comunicação com os servidores da Samsung: {ex.Message}",
                    regResult,
                    lastSvcState,
                    null,
                    device.FirmwareVersion,
                    logs);
            }
        }

        private static Device CloneDeviceWithFirmware(Device source, string firmwareVersion)
        {
            return new Device
            {
                Model = source.Model,
                CustomerCode = source.CustomerCode,
                DeviceName = source.DeviceName,
                FirmwareVersion = firmwareVersion,
                DeviceId = source.DeviceId,
                SerialNumber = source.SerialNumber,
                DeviceTypeCode = source.DeviceTypeCode,
                Manufacturer = source.Manufacturer,
                LanguageCode = source.LanguageCode,
                Mcc = source.Mcc,
                Mnc = source.Mnc,
                TelephonyMcc = source.TelephonyMcc,
                TelephonyMnc = source.TelephonyMnc,
                FotaClientVersion = source.FotaClientVersion,
                WifiOnly = source.WifiOnly,
                DevNetworkConnType = source.DevNetworkConnType,
                ModemZeroBilling = source.ModemZeroBilling,
                CountryIsoCode = source.CountryIsoCode,
                AidCode = source.AidCode,
                InitialUpdate = source.InitialUpdate,
                UniqueNumber = source.UniqueNumber,
                Terms = source.Terms,
                TermsVersion = source.TermsVersion,
                CorpId = source.CorpId,
                CarrierId = source.CarrierId,
                EeFlag = source.EeFlag,
                PpVersion = source.PpVersion,
                LduFlag = source.LduFlag,
                AuthenticateType = source.AuthenticateType,
                AppCert = source.AppCert,
                SakCert = source.SakCert,
                RootCert = source.RootCert,
                ExtraDevInfoNodes = new Dictionary<string, string>(source.ExtraDevInfoNodes, StringComparer.Ordinal)
            };
        }
    }
}
