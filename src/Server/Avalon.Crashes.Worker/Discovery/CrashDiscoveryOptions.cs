namespace Avalon.Crashes.Worker.Discovery;

public sealed class CrashDiscoveryOptions
{
    public const int PageBudget = 100;
    public const int BackfillBudget = 25;
    public const int VersionBatchSize = Avalon.Crashes.Persistence.DiscoveryCursor.VersionBatchSize;
    /// <summary>The wait after a cycle that queued a new report, failed, or found the bucket unreachable.</summary>
    public static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(60);
    /// <summary>The longest wait while cycles find nothing: it doubles from <see cref="PollInterval" /> up to this.</summary>
    public static readonly TimeSpan IdlePollInterval = TimeSpan.FromMinutes(10);
}
