using SamsungFumoClient;
using SamsungFumoClient.Network;
using SamsungFumoClient.Utils;

namespace SamsungFumoScraper.Model;

public sealed class TransactionLogItem
{
    public TransactionLogItem(FumoLogEntry entry)
    {
        Timestamp = entry.Timestamp;
        Severity = entry.Severity;
        Stage = entry.Stage;
        Message = entry.Message;
    }

    public DateTimeOffset Timestamp { get; }
    public Log.Severity Severity { get; }
    public string Stage { get; }
    public string Message { get; }
}