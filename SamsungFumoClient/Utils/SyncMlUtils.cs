using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using SamsungFumoClient.SyncML;
using SamsungFumoClient.SyncML.Commands;
using SamsungFumoClient.SyncML.Elements;
using SamsungFumoClient.SyncML.Enum;

namespace SamsungFumoClient.Utils
{
    public static class SyncMlUtils
    {
        public static bool IsAuthorizationAccepted(Cmd[]? cmds)
        {
            var flat = FlattenCommands(cmds);
            if (flat.Length > 0)
            {
                if (flat.Any(cmd => cmd is Status { Cmd: "SyncHdr", Data: "212" or "200" }))
                {
                    return true;
                }
            }
            else
            {
                Log.W("SyncMlUtils.IsAuthorizationAccepted: Unknown state: No commands answered by server");
            }

            return false;
        }

        public static Cmd[] FlattenCommands(Cmd[]? cmds)
        {
            if (cmds == null || cmds.Length == 0)
            {
                return Array.Empty<Cmd>();
            }

            var result = new List<Cmd>();
            foreach (var cmd in cmds)
            {
                result.Add(cmd);
                switch (cmd)
                {
                    case Atomic atomic when atomic.Cmds != null:
                        result.AddRange(FlattenCommands(atomic.Cmds));
                        break;
                    case Sequence sequence when sequence.Cmds != null:
                        result.AddRange(FlattenCommands(sequence.Cmds));
                        break;
                }
            }

            return result.ToArray();
        }

        public static bool HasCommand<T>(Cmd[]? cmds)
        {
            return FlattenCommands(cmds).Any(cmd => cmd is T);
        }

        public static bool HasServerAborted(Cmd[]? cmds)
        {
            return FlattenCommands(cmds).Any(cmd => cmd is Alert { Data: AlertTypes.SESSION_ABORT });
        }

        public static Cmd[] BuildGetResults(SyncDocument? doc, (string path, string value)[] dataSource,
            int cmdIdStart = 1)
        {
            if (doc?.SyncHdr == null)
            {
                Log.E("SyncMlUtils.BuildGetResponse: Null header");
                throw new ArgumentNullException(nameof(doc));
            }

            var cmds = FlattenCommands(doc.SyncBody?.Cmds);
            if (!cmds.Any(c => c is Get))
            {
                return Array.Empty<Cmd>();
            }

            var newCmds = new List<Cmd>();
            var currentNewCmdId = cmdIdStart;
            foreach (var cmd in cmds)
            {
                if (cmd is not Get)
                {
                    continue;
                }

                if ((cmd.Item?.Length ?? 0) != 1)
                {
                    Log.W($"SyncMlUtils.BuildGetResponse: GET request ({cmd.CmdID}) contained {cmd.Item?.Length ?? 0} instead of 1 target");
                    continue;
                }

                var locUri = cmd.Item?[0].Target?.LocURI;
                if (locUri == null)
                {
                    Log.W($"SyncMlUtils.BuildGetResponse: GET request ({cmd.CmdID}) contained an item without a target");
                    continue;
                }

                string? valueResult = null;
                foreach (var (path, value) in dataSource)
                {
                    if (string.Equals(path, locUri, StringComparison.Ordinal))
                    {
                        valueResult = value;
                        break;
                    }
                }

                if (valueResult == null)
                {
                    Log.W($"SyncMlUtils.BuildGetResponse: Unable to find value for path '{locUri}' (GET request {cmd.CmdID})");
                    newCmds.Add(new Status
                    {
                        CmdRef = cmd.CmdID,
                        MsgRef = doc.SyncHdr.MsgID,
                        CmdID = currentNewCmdId++,
                        Cmd = "Get",
                        TargetRef = locUri,
                        Data = "404"
                    });
                    continue;
                }

                var status = new Status
                {
                    CmdRef = cmd.CmdID,
                    MsgRef = doc.SyncHdr.MsgID,
                    CmdID = currentNewCmdId++,
                    Cmd = "Get",
                    TargetRef = locUri,
                    Data = "200"
                };

                var result = new Results
                {
                    CmdRef = cmd.CmdID,
                    MsgRef = doc.SyncHdr.MsgID,
                    CmdID = currentNewCmdId++,
                    Item = new Item[]
                    {
                        new()
                        {
                            Source = new Source
                            {
                                LocURI = locUri
                            },
                            Meta = new Meta
                            {
                                Format = "chr",
                                Type = "text/plain",
                                Size = valueResult.Length
                            },
                            Data = new PcData
                            {
                                Data = valueResult
                            }
                        }
                    }
                };

                newCmds.Add(status);
                newCmds.Add(result);
            }

            return newCmds.ToArray();
        }

        public static Item[] BuildItemList(IEnumerable<(string path, string value)> dataSource)
        {
            var itemList = new List<Item>();
            foreach (var (path, value) in dataSource)
            {
                itemList.Add(new Item
                {
                    Source = new Source
                    {
                        LocURI = path
                    },
                    Data = new PcData
                    {
                        Data = value
                    }
                });
            }

            return itemList.ToArray();
        }

        public static Item? FindItemByTargetUri<T>(SyncDocument? doc, string targetUri)
        {
            var cmds = FlattenCommands(doc?.SyncBody?.Cmds);
            foreach (var cmd in cmds)
            {
                if (cmd is not T || (cmd.Item?.Length ?? 0) <= 0)
                {
                    continue;
                }

                foreach (var item in cmd.Item ?? Array.Empty<Item>())
                {
                    var locUri = item.Target?.LocURI;
                    if (locUri == null)
                    {
                        continue;
                    }

                    if (string.Equals(locUri, targetUri, StringComparison.OrdinalIgnoreCase))
                    {
                        return item;
                    }
                }
            }

            return null;
        }

        public static string? FindFirmwareUpdateUri(SyncDocument? doc)
        {
            var cmds = FlattenCommands(doc?.SyncBody?.Cmds);
            Item? pkgItem = null;

            foreach (var cmd in cmds)
            {
                if (cmd is not Replace || cmd.Item == null)
                {
                    continue;
                }

                foreach (var item in cmd.Item)
                {
                    var targetUri = item.Target?.LocURI;
                    if (targetUri != null && targetUri.EndsWith("/PkgURL", StringComparison.OrdinalIgnoreCase))
                    {
                        pkgItem = item;
                        break;
                    }
                }

                if (pkgItem != null)
                {
                    break;
                }
            }

            var raw = pkgItem?.Data?.Data ?? string.Empty;
            var cleaned = Regex.Replace(raw, @"[\s-[\p{Zs}\t]]+", "");
            cleaned = WebUtility.HtmlDecode(cleaned).Trim();

            if (string.IsNullOrWhiteSpace(cleaned) || !Uri.IsWellFormedUriString(cleaned, UriKind.Absolute))
            {
                return null;
            }

            return cleaned;
        }

        public static Cmd[] BuildSuccessResponses(SyncDocument? doc,
            (string cmdType, string code)[]? responseMap = null, int cmdIdStart = 1)
        {
            if (doc?.SyncHdr == null)
            {
                Log.E("SyncMlUtils.BuildSuccessResponses: Null header");
                throw new ArgumentNullException(nameof(doc));
            }

            var cmds = doc.SyncBody?.Cmds;
            if (cmds == null || cmds.Length == 0)
            {
                return Array.Empty<Cmd>();
            }

            var newCmds = new List<Cmd>();
            var currentNewCmdId = cmdIdStart;
            foreach (var cmd in cmds)
            {
                if (cmd is Status or Results)
                {
                    continue;
                }

                var cmdName = cmd.GetType().Name;
                var responseCode = "200";
                foreach (var (cmdType, code) in responseMap ?? Array.Empty<(string, string)>())
                {
                    if (string.Equals(cmdType, cmdName, StringComparison.OrdinalIgnoreCase))
                    {
                        responseCode = code;
                        break;
                    }
                }

                if (cmd is Atomic or Sequence)
                {
                    newCmds.Add(new Status
                    {
                        CmdRef = cmd.CmdID,
                        MsgRef = doc.SyncHdr.MsgID,
                        CmdID = currentNewCmdId++,
                        Cmd = cmdName,
                        Data = responseCode
                    });
                    continue;
                }

                if (cmd is Alert alert)
                {
                    newCmds.Add(new Status
                    {
                        CmdRef = alert.CmdID,
                        MsgRef = doc.SyncHdr.MsgID,
                        CmdID = currentNewCmdId++,
                        Cmd = cmdName,
                        TargetRef = alert.Item?.FirstOrDefault()?.Target?.LocURI,
                        Data = responseCode
                    });
                    continue;
                }

                if (cmd.Item == null || cmd.Item.Length == 0)
                {
                    continue;
                }

                foreach (var cmdItem in cmd.Item)
                {
                    var locUri = cmdItem.Target?.LocURI ?? cmdItem.Source?.LocURI;
                    if (locUri == null)
                    {
                        Log.W($"SyncMlUtils.BuildSuccessResponses: {cmdName} request ({cmd.CmdID}) contained an item without a target");
                        continue;
                    }

                    newCmds.Add(new Status
                    {
                        CmdRef = cmd.CmdID,
                        MsgRef = doc.SyncHdr.MsgID,
                        CmdID = currentNewCmdId++,
                        Cmd = cmdName,
                        TargetRef = locUri,
                        Data = responseCode
                    });
                }
            }

            return newCmds.ToArray();
        }

        public static int ExtractSvcState(Cmd[]? cmds)
        {
            var flat = FlattenCommands(cmds);
            foreach (var cmd in flat)
            {
                if (cmd.Item == null)
                {
                    continue;
                }

                foreach (var item in cmd.Item)
                {
                    var uri = item.Target?.LocURI ?? item.Source?.LocURI;
                    if (uri != null && uri.EndsWith("SvcState", StringComparison.OrdinalIgnoreCase))
                    {
                        if (int.TryParse(item.Data?.Data?.Trim(), out var state))
                        {
                            return state;
                        }
                    }
                }
            }

            return -1;
        }
    }
}