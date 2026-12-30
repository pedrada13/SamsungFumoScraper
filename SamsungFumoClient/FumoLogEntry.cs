using System;
using System.Collections.Generic;
using SamsungFumoClient.Network;
using SamsungFumoClient.Utils;

namespace SamsungFumoClient
{
    public sealed record FumoLogEntry(
        DateTimeOffset Timestamp,
        Log.Severity Severity,
        string Stage,
        string Message);

    public enum FumoOutcome
    {
        Found,
        UpToDate_260,
        NoSuitableFirmware_220,
        AuthFailed,
        RegistrationFailed,
        SessionAborted,
        NoPackageUrl,
        DescriptorFailed,
        NetworkError,
        Cancelled
    }

    public sealed record FumoProgressUpdate(
        int StepIndex,
        string StepTitle,
        FumoLogEntry? LogEntry = null);

    public sealed class FumoWorkflowOptions
    {
        public Device Device { get; init; } = new();
        public string RegisterUrl { get; init; } = OspHttpClient.DefaultRegisterUrl;
        public string DmServerUrl { get; init; } = OspHttpClient.DefaultDmServerUrl;
        public bool SkipRegistration { get; init; }
        public int AlertInitType { get; init; } = 3;
        public int MaxAuthAttempts { get; init; } = 5;
        public int MaxSyncSteps { get; init; } = 12;
        public bool IncludeRawSyncMlTrace { get; init; }
    }

    public sealed record FumoWorkflowResult(
        bool Success,
        FumoOutcome Outcome,
        string Message,
        RegistrationResult? Registration,
        int? SvcState,
        FirmwareObject? Firmware,
        string? BaseFirmwareUsed,
        IReadOnlyList<FumoLogEntry> Logs);
}
