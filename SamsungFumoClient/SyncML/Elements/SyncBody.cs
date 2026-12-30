using System;
using SamsungFumoClient.SyncML.Commands;
using SamsungFumoClient.SyncML.Enum;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient.SyncML.Elements
{
    public class SyncBody : IXmlElement
    {
        public Cmd[]? Cmds { set; get; }

        public Meta? Meta { set; get; }
        public bool IsFinal { set; get; } = true;

        public void Write(SyncMlWriter writer)
        {
            AssertUtils.AreRequiredPropsNonNull(this);

            writer.WriteStartElement(WbxmlElement.SYNCBODY);
            {
                if (Cmds != null)
                {
                    foreach (var cmd in Cmds)
                    {
                        cmd.Write(writer);
                    }
                }

                if (IsFinal)
                {
                    writer.WriteSelfClosingElement(WbxmlElement.FINAL);
                }
            }
            writer.WriteEndElement();
        }

        public IXmlElement Parse(SyncMlParser parser, object? param = null)
        {
            var checkElementResult = parser.ParseCheckElement(WbxmlElement.SYNCBODY);
            if (checkElementResult != 0)
            {
                throw new SyncMlParseException(checkElementResult);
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
                    case WbxmlElement.ADD:
                        ParseCommand(parser, () => new Add().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.ALERT:
                        ParseCommand(parser, () => new Alert().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.ATOMIC:
                        ParseCommand(parser, () => new Atomic().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.COPY:
                        ParseCommand(parser, () => new Copy().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.DELETE:
                        ParseCommand(parser, () => new Delete().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.EXEC:
                        ParseCommand(parser, () => new Exec().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.FINAL:
                        parser.ParseBlankElement(element);
                        continue;
                    case WbxmlElement.GET:
                        ParseCommand(parser, () => new Get().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.MAP:
                        Log.E("Parser: Map not implemented");
                        throw new SyncMlParseException(WbxmlError.NOT_IMPLEMENTED);
                    case WbxmlElement.PUT:
                        Log.E("Parser: Put not implemented");
                        throw new SyncMlParseException(WbxmlError.NOT_IMPLEMENTED);
                    case WbxmlElement.REPLACE:
                        ParseCommand(parser, () => new Replace().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.RESULTS:
                        ParseCommand(parser, () => new Results().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.SEQUENCE:
                        ParseCommand(parser, () => new Sequence().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.STATUS:
                        ParseCommand(parser, () => new Status().Parse(parser), ref error);
                        continue;
                    case WbxmlElement.SYNC:
                        Log.E("Parser: Sync not implemented");
                        throw new SyncMlParseException(WbxmlError.NOT_IMPLEMENTED);
                    default:
                        error = WbxmlError.UNKNOWN;
                        continue;
                }
            } while (error == 0);

            throw new SyncMlParseException(error);
        }

        private void ParseCommand(SyncMlParser parser, Func<IXmlElement> factory, ref WbxmlError error)
        {
            try
            {
                Cmds ??= Array.Empty<Cmd>();
                Cmds = Cmds.ArrayPush(factory());
            }
            catch (SyncMlParseException ex)
            {
                error = ex.WbXmlError;
            }
        }
    }
}