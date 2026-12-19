namespace Maqtoop.LocalHost;

internal enum HostState
{
    Unknown,
    Starting,
    Ready,
    NeedsAdmin,
    PortOccupied,
    MigrationFailed,
    DiskSpaceLow,
    Stopped,
    Stopping,
    MissingRuntime,
    Error
}

internal enum ProbeStatus
{
    Unknown,
    Healthy,
    Unavailable,
    Conflict
}

internal sealed record HostSnapshot(
    HostState State,
    string StatusHeadline,
    string StatusDetail,
    ProbeStatus ApiStatus,
    ProbeStatus DatabaseStatus,
    bool? NeedsAdmin,
    DateTimeOffset? LastCheckedAt,
    bool AdminWindowOpen,
    bool MerchantWindowOpen,
    string? LastErrorRedacted,
    bool CanStart,
    bool CanRetry,
    bool CanStop,
    bool CanOpenAdmin,
    bool CanOpenMerchant,
    string? MerchantBlockedReason,
    string Version,
    int ApiPort,
    int ControlPort,
    string ScopeLabel,
    long? DiskFreeBytes,
    bool DiskLowWarning);
