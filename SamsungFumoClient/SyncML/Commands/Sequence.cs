using System;
using SamsungFumoClient.SyncML.Elements;
using SamsungFumoClient.SyncML.Enum;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient.SyncML.Commands
{
    public class Sequence : Cmd
    {
        public Cmd[]? Cmds { set; get; }
        public Meta? Meta { set; get; }

        public override void Write(SyncMlWriter writer)
        {
            AssertUtils.AreRequiredPropsNonNull(this);

            writer.WriteStartElement(WbxmlElement.SEQUENCE);
            {
                base.Write(writer);
                Meta?.Write(writer);
                if (Cmds != null)
                {
                    foreach (var cmd in Cmds)
                    {
                        cmd.Write(writer);
                    }
                }
            }
            writer.WriteEndElement();
        }

        public override IXmlElement Parse(SyncMlParser parser, object? _ = null)
        {
            var check = parser.ParseCheckElement(WbxmlElement.SEQUENCE);
            if (check != WbxmlError.ERR_OK)
            {
                throw new SyncMlParseException(check);
            }

            var error = parser.ZeroBitTagCheck();
            if (error == WbxmlError.ZEROBIT_TAG)
            {
                return this;
            }

            if (error != WbxmlError.ERR_OK)
            {
                throw new SyncMlParseException(error);
            }

            do
            {
                var element = parser.CurrentElement();
                switch (element)
                {
                    case WbxmlElement.END:
                        parser.ParseReadElement();
                        return this;
                    case WbxmlElement.CODEPAGE:
                        parser.ParseReadElement();
                        element = parser.ParseReadElement();
                        parser.CurrentCodePage = (WbxmlCodepage) element;
                        continue;
                    case WbxmlElement.CMDID:
                        error = parser.ParseElement(element);
                        CmdID = int.Parse(parser.CurrentInnerText);
                        continue;
                    case WbxmlElement.META:
                        Meta = (Meta) new Meta().Parse(parser);
                        continue;
                    case WbxmlElement.NORESP:
                        IsNoResp = (int) parser.ParseBlankElement(element);
                        continue;
                    case WbxmlElement.ADD:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Add().Parse(parser));
                        continue;
                    case WbxmlElement.ALERT:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Alert().Parse(parser));
                        continue;
                    case WbxmlElement.ATOMIC:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Atomic().Parse(parser));
                        continue;
                    case WbxmlElement.COPY:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Copy().Parse(parser));
                        continue;
                    case WbxmlElement.DELETE:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Delete().Parse(parser));
                        continue;
                    case WbxmlElement.EXEC:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Exec().Parse(parser));
                        continue;
                    case WbxmlElement.GET:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Get().Parse(parser));
                        continue;
                    case WbxmlElement.REPLACE:
                        Cmds = (Cmds ?? Array.Empty<Cmd>()).ArrayPush(new Replace().Parse(parser));
                        continue;
                    default:
                        error = WbxmlError.UNKNOWN_ELEMENT;
                        continue;
                }
            } while (error == WbxmlError.ERR_OK);

            throw new SyncMlParseException(error);
        }
    }
}
