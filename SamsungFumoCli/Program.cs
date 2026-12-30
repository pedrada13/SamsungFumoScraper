using System.Text.RegularExpressions;
using SamsungFumoClient;
using SamsungFumoClient.Network;
using SamsungFumoClient.Utils;

namespace SamsungFumoCli;

internal static class Program
{
    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            PrintUsage();
            return 0;
        }

        var command = args[0].ToLowerInvariant();
        var options = ParseArgs(args.Skip(1).ToArray());

        try
        {
            return command switch
            {
                "versions" => await RunVersionsAsync(options),
                "fetch" => await RunFetchAsync(options),
                _ => UnknownCommand(command)
            };
        }
        catch (OperationCanceledException)
        {
            Console.Error.WriteLine("Operação cancelada.");
            return 130;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"ERRO: {ex.Message}");
            return 1;
        }
    }

    private static int UnknownCommand(string command)
    {
        Console.Error.WriteLine($"Comando desconhecido: '{command}'. Use --help para ver as opções.");
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine("""
            SamsungFumoCli — Utilitário local para consultar e baixar deltas OTA da Samsung (FUMO / OMA-DM)

            Uso:
              SamsungFumoCli versions --model <MODELO> --csc <CSC>
              SamsungFumoCli fetch --model <MODELO> --csc <CSC> --imei <IMEI|DEVICE_ID> [opções]

            Subcomandos:
              versions                  Consulta o version.xml público e lista builds com delta disponível.
              fetch                     Executa o fluxo FotaAgent (registro OSP + SyncML DM) para obter o link OTA.

            Opções do comando 'fetch':
              --model <MODELO>          Ex: SM-S711B (obrigatório)
              --csc <CSC>               Ex: ZTO, EUX, INS (obrigatório)
              --imei <IMEI|ID>          IMEI (15 dígitos) ou Device ID com prefixo SN:/TWID: (obrigatório)
              --serial <SN>             Número de série do aparelho (recomendado para Android)
              --firmware <AP/CSC/CP>    Firmware atual instalado (se omitido, usa rcount=1 do version.xml)
              --wifi-only               Omite SIMCardMcc/SIMCardMnc (tablets Wi-Fi)
              --mcc <MCC>               MCC (padrão: 724)
              --mnc <MNC>               MNC (padrão: 05)
              --lang <LANG>             Idioma DevInfo (padrão: en-US)
              --fota-ver <VER>          Versão FotaClientVer (padrão: 4.5.18)
              --device-type <TIPO>      Ex: "PHONE DEVICE", "TABLET DEVICE" (padrão: "PHONE DEVICE")
              --aid-code <AID>          AidCode (TSS 2.0, opcional)
              --skip-register           Pula a etapa de registro OSP (dispositivo já registrado)
              --alert-type <1|3>        1=UserInitiated, 3=DeviceInitiated (padrão: 3)
              --download [ARQUIVO]      Baixa o arquivo .bin diretamente da CDN Samsung
              --verify-md5              Verifica o hash MD5 após o download (quando informado no descriptor)
              --verbose                 Exibe logs detalhados de protocolo
              --help, -h                Mostra esta ajuda

            Exemplos:
              SamsungFumoCli versions --model SM-S711B --csc ZTO
              SamsungFumoCli fetch --model SM-S711B --csc ZTO --imei 351234567890123 --serial R5CR1234ABC --firmware S711BXXSJGZI6/S711BOWOJGZI6/S711BXXSJGZI6
            """);
    }

    private static async Task<int> RunVersionsAsync(ParsedArgs opts)
    {
        var model = opts.Get("model", "m");
        var csc = opts.Get("csc", "c");
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(csc))
        {
            Console.Error.WriteLine("ERRO: informe --model e --csc.");
            return 2;
        }

        Console.WriteLine($"Consultando version.xml para {model.ToUpperInvariant()} ({csc.ToUpperInvariant()})...");
        var info = await PollingHttpClient.FetchVersionInfoAsync(model, csc);

        Console.WriteLine();
        Console.WriteLine($"Modelo:         {info.Model}");
        Console.WriteLine($"CSC:            {info.CustomerCode}");
        Console.WriteLine($"Última versão:  {info.LatestVersion ?? "N/A"}");
        Console.WriteLine($"Android OS:     {info.LatestOsVersion ?? "N/A"}");
        Console.WriteLine($"Total caminhos: {info.UpgradePaths.Count}");
        Console.WriteLine();

        if (info.UpgradePaths.Count == 0)
        {
            Console.WriteLine("Nenhum caminho de upgrade listado.");
            return 0;
        }

        Console.WriteLine($"{"SALTOS",-8} {"TAMANHO",-12} FIRMWARE BASE (AP/CSC/CP)");
        Console.WriteLine(new string('-', 76));
        foreach (var entry in info.UpgradePaths)
        {
            var rcount = entry.RebootCount?.ToString() ?? "-";
            var size = entry.FirmwareSize.HasValue ? DeviceUtils.FormatBytes(entry.FirmwareSize.Value) : "N/A";
            Console.WriteLine($"{rcount,-8} {size,-12} {entry.FirmwareVersion}");
        }

        return 0;
    }

    private static async Task<int> RunFetchAsync(ParsedArgs opts)
    {
        var model = opts.Get("model", "m");
        var csc = opts.Get("csc", "c");
        var imei = opts.Get("imei", "i");
        if (string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(csc) || string.IsNullOrWhiteSpace(imei))
        {
            Console.Error.WriteLine("ERRO: informe --model, --csc e --imei.");
            return 2;
        }

        var verbose = opts.HasFlag("verbose", "v");
        var wifiOnly = opts.HasFlag("wifi-only");
        var skipRegister = opts.HasFlag("skip-register");
        var verifyMd5 = opts.HasFlag("verify-md5");
        var shouldDownload = opts.HasFlag("download");
        var explicitOutFile = opts.Get("download");

        var alertInitType = int.TryParse(opts.Get("alert-type"), out var parsedAlert) && parsedAlert == 1 ? 1 : 3;
        var defaultPrefix = wifiOnly ? "SN" : "IMEI";
        var normalizedModel = model.Trim().ToUpperInvariant();
        var normalizedCsc = csc.Trim().ToUpperInvariant();

        var device = new Device
        {
            Model = normalizedModel,
            CustomerCode = normalizedCsc,
            DeviceId = DeviceUtils.NormalizeDeviceId(imei, defaultPrefix),
            SerialNumber = opts.Get("serial", "s") ?? string.Empty,
            FirmwareVersion = opts.Get("firmware", "f"),
            WifiOnly = wifiOnly,
            DeviceTypeCode = opts.Get("device-type") ?? (wifiOnly ? "TABLET DEVICE" : "PHONE DEVICE"),
            Mcc = opts.Get("mcc") ?? "724",
            Mnc = opts.Get("mnc") ?? "05",
            LanguageCode = opts.Get("lang") ?? DeviceUtils.DefaultLanguageCode,
            FotaClientVersion = opts.Get("fota-ver") ?? DeviceUtils.DefaultFotaVersion,
            AidCode = opts.Get("aid-code")
        };

        var workflowOptions = new FumoWorkflowOptions
        {
            Device = device,
            SkipRegistration = skipRegister,
            AlertInitType = alertInitType,
            IncludeRawSyncMlTrace = verbose
        };

        var progress = new Progress<FumoProgressUpdate>(update =>
        {
            if (update.LogEntry == null)
            {
                return;
            }

            if (!verbose && update.LogEntry.Severity is Log.Severity.VRB or Log.Severity.DBG)
            {
                return;
            }

            Console.WriteLine($"[{update.LogEntry.Timestamp.ToLocalTime():HH:mm:ss}] [{update.LogEntry.Severity}] [{update.LogEntry.Stage}] {update.LogEntry.Message}");
        });

        var result = await FumoWorkflow.ExecuteAsync(workflowOptions, progress);
        Console.WriteLine();

        if (!result.Success || result.Firmware == null)
        {
            Console.WriteLine($"Status: {result.Outcome}");
            Console.WriteLine(result.Message);
            return result.Outcome == FumoOutcome.UpToDate_260 ? 0 : 1;
        }

        var fw = result.Firmware;
        var outFile = !string.IsNullOrWhiteSpace(explicitOutFile)
            ? explicitOutFile
            : BuildSuggestedFileName(normalizedModel, result.BaseFirmwareUsed, fw.Version?.RawVersion);

        Console.WriteLine("=== PACOTE OTA DELTA ENCONTRADO ===");
        Console.WriteLine($"Base Firmware:   {result.BaseFirmwareUsed ?? "N/A"}");
        Console.WriteLine($"Target Firmware: {fw.Version?.RawVersion ?? "N/A"}");
        Console.WriteLine($"One UI:          {fw.OneUiVersion ?? "N/A"}");
        Console.WriteLine($"Security Patch:  {fw.SecurityPatchVersion ?? "N/A"}");
        Console.WriteLine($"Tamanho:         {DeviceUtils.FormatBytes(fw.Size)} ({fw.Size} bytes)");
        Console.WriteLine($"MD5:             {fw.Md5 ?? "N/A"}");
        Console.WriteLine($"URL direta:      {fw.Uri}");
        Console.WriteLine();
        Console.WriteLine("Comando curl:");
        Console.WriteLine($"  curl -L -A \"samsung {normalizedModel} SyncML DM Client\" -o \"{outFile}\" \"{fw.Uri}\"");

        if (!string.IsNullOrWhiteSpace(fw.Description))
        {
            Console.WriteLine();
            Console.WriteLine("--- Changelog ---");
            Console.WriteLine(fw.Description);
            Console.WriteLine("-----------------");
        }

        if (shouldDownload)
        {
            Console.WriteLine();
            Console.WriteLine($"Baixando para '{outFile}'...");
            var osp = new OspHttpClient();
            long lastPercent = -1;
            var dlProgress = new Progress<FirmwareDownloadProgress>(p =>
            {
                if (p.TotalBytes is > 0)
                {
                    var pct = (p.BytesDownloaded * 100) / p.TotalBytes.Value;
                    if (pct != lastPercent)
                    {
                        lastPercent = pct;
                        Console.Write($"\r  Progresso: {pct,3}% ({DeviceUtils.FormatBytes(p.BytesDownloaded)} / {DeviceUtils.FormatBytes(p.TotalBytes.Value)})   ");
                    }
                }
                else
                {
                    Console.Write($"\r  Baixados: {DeviceUtils.FormatBytes(p.BytesDownloaded)}   ");
                }
            });

            var (bytesWritten, md5Hex) = await osp.DownloadFirmwareToFileAsync(fw.Uri, outFile, normalizedModel, dlProgress);
            Console.WriteLine();
            Console.WriteLine($"Download concluído: {DeviceUtils.FormatBytes(bytesWritten)} ({outFile})");
            Console.WriteLine($"MD5 calculado:      {md5Hex}");

            if (verifyMd5 && !string.IsNullOrWhiteSpace(fw.Md5))
            {
                if (string.Equals(md5Hex, fw.Md5.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    Console.WriteLine("Verificação MD5: OK ✓");
                }
                else
                {
                    Console.Error.WriteLine($"ERRO: MD5 divergente! Esperado={fw.Md5}, Obtido={md5Hex}");
                    return 3;
                }
            }
        }

        return 0;
    }

    private static string BuildSuggestedFileName(string model, string? baseFirmware, string? targetFirmware)
    {
        var safeModel = Regex.Replace(model.ToUpperInvariant(), @"[^A-Za-z0-9._-]", "");
        var baseTail = Tail(baseFirmware);
        var targetTail = Tail(targetFirmware);
        if (!string.IsNullOrEmpty(baseTail) && !string.IsNullOrEmpty(targetTail))
        {
            return $"{safeModel}_{baseTail}_to_{targetTail}.bin";
        }

        if (!string.IsNullOrEmpty(targetTail))
        {
            return $"{safeModel}_{targetTail}.bin";
        }

        return $"{safeModel}_ota_update.bin";

        static string Tail(string? fw)
        {
            if (string.IsNullOrWhiteSpace(fw)) return string.Empty;
            var head = fw.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0];
            var tail = head.Length > 6 ? head[^6..] : head;
            return Regex.Replace(tail, @"[^A-Za-z0-9._-]", "");
        }
    }

    private static ParsedArgs ParseArgs(string[] args)
    {
        var values = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var flags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < args.Length; i++)
        {
            var token = args[i];
            if (!token.StartsWith('-'))
            {
                continue;
            }

            var key = token.TrimStart('-');
            if (i + 1 < args.Length && !args[i + 1].StartsWith('-'))
            {
                values[key] = args[i + 1];
                flags.Add(key);
                i++;
            }
            else
            {
                values[key] = null;
                flags.Add(key);
            }
        }

        return new ParsedArgs(values, flags);
    }

    private sealed class ParsedArgs(Dictionary<string, string?> values, HashSet<string> flags)
    {
        public string? Get(params string[] keys)
        {
            foreach (var key in keys)
            {
                if (values.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
                {
                    return val;
                }
            }

            return null;
        }

        public bool HasFlag(params string[] keys)
        {
            return keys.Any(flags.Contains);
        }
    }
}
