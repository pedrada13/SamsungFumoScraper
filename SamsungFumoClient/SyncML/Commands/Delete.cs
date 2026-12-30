using SamsungFumoClient.SyncML.Elements;
using SamsungFumoClient.SyncML.Enum;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient.SyncML.Commands
{
    public class Delete : Cmd
    {
        public Cred? Cred { set; get; }
        public Meta? Meta { set; get; }

        public override void Write(SyncMlWriter writer)
        {
            AssertUtils.AreRequiredPropsNonNull(this);

            writer.WriteStartElement(WbxmlElement.DELETE);
            {
                base.Write(writer);
                Cred?.Write(writer);
                Meta?.Write(writer);
            }
            writer.WriteEndElement();
        }

        public override IXmlElement Parse(SyncMlParser parser, object? _ = null)
        {
            var check = parser.ParseCheckElement(WbxmlElement.DELETE);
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
                    case WbxmlElement.CRED:
                        Cred = (Cred) new Cred().Parse(parser);
                        continue;
                    case WbxmlElement.ITEM:
                        Item = parser.ParseItemlist(Item);
                        continue;
                    case WbxmlElement.META:
                        Meta = (Meta) new Meta().Parse(parser);
                        continue;
                    case WbxmlElement.NORESP:
                        IsNoResp = (int) parser.ParseBlankElement(element);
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
