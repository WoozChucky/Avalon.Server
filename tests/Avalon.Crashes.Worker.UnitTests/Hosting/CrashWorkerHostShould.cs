using System.Collections.Concurrent;
using Avalon.Crashes.Persistence;
using Avalon.Crashes.Worker.Diagnostics;
using Avalon.Crashes.Worker.Discovery;
using Avalon.Crashes.Worker.Maintenance;
using Avalon.Crashes.Worker.Processing;
using Avalon.Crashes.Worker.Storage;
using Avalon.Crashes.Worker.Symbols;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace Avalon.Crashes.Worker.UnitTests.Hosting;

public sealed class CrashWorkerHostShould
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Should_recover_discovery_denial_without_a_processable_report_but_preserve_symbol_denial(bool rejectedOnly)
    {
        var clock = new FakeTimeProvider();
        var state = new CrashWorkerState(clock) { ToolsReady = true };
        state.Purged(state.DatabaseGeneration);
        var backoff = new CrashProcessingBackoff();
        var objects = new DiscoveryObjects(clock) { RejectedOnly = rejectedOnly };
        var queue = new DiscoveryQueue();
        string scratch = Path.Combine(Path.GetTempPath(), "probe-crash-" + Guid.NewGuid().ToString("N"));
        var workspace = new CrashWorkspace(new() { ScratchRoot = scratch });
        var processor = new CrashProcessor(queue, objects, workspace, new DeniedSymbolsPipeline(), new(), backoff, clock);
        using var metrics = new CrashMetrics();
        var runtime = new CrashWorkerRuntime(null!, null!, null!, workspace, null!, new CrashDiscovery(objects, new Cursor(), queue, clock),
            queue, processor, backoff, state, metrics, new(), new(), clock, NullLoggerFactory.Instance);
        var health = new CrashHealthCheck(state, backoff);
        try
        {
            await runtime.DiscoverAsync(default);
            Assert.NotNull(backoff.State);
            clock.Advance(TimeSpan.FromMinutes(6));
            objects.Denied = false;
            await runtime.DiscoverAsync(default);
            await runtime.ProcessOneAsync(default);
            Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(new())).Status);
            Assert.Equal(rejectedOnly, queue.Discovered > 0);

            queue.NextLease = new(Guid.NewGuid(), Guid.NewGuid(), new("1.2.3/2000-01-01/11111111111111111111111111111111.zip", "etag", 1, clock.GetUtcNow()),
                1, 0, clock.GetUtcNow(), clock.GetUtcNow(), clock.GetUtcNow().AddDays(90), clock.GetUtcNow().AddMinutes(10));
            await runtime.ProcessOneAsync(default);
            CrashProcessingBackoffState denial = Assert.IsType<CrashProcessingBackoffState>(backoff.State);
            clock.Advance(TimeSpan.FromMinutes(6));
            await runtime.DiscoverAsync(default);
            Assert.Same(denial, backoff.State);
            Assert.Equal(HealthStatus.Unhealthy, (await health.CheckHealthAsync(new())).Status);
            var recoveredSymbols = new CrashHealthySymbolStore(new Symbols { Available = true }, state, backoff);
            await recoveredSymbols.DownloadOriginalAsync(null!, false, "unused", 1, new(), default);
            Assert.Null(backoff.State);
            Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(new())).Status);
        }
        finally { if (Directory.Exists(scratch)) Directory.Delete(scratch, true); }
    }

    [Fact]
    public async Task Should_keep_a_required_symbols_outage_degraded_until_that_dependency_recovers()
    {
        var clock = new FakeTimeProvider();
        var state = new CrashWorkerState(clock) { ToolsReady = true, StorageReady = true };
        state.Purged(state.DatabaseGeneration);
        var inner = new Symbols();
        var store = new CrashHealthySymbolStore(inner, state);
        var health = new CrashHealthCheck(state, new());
        await Assert.ThrowsAsync<CrashSymbolException>(() => store.DownloadOriginalAsync(null!, false, "unused", 1, new(), default));
        Assert.False(state.IntakeReady);
        // A successful crash-bucket LIST is not a symbol-store probe.
        state.StorageReady = true;
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(state.IntakeReady);
        Assert.Equal(HealthStatus.Unhealthy, (await health.CheckHealthAsync(new())).Status);
        inner.Available = true;
        await store.DownloadOriginalAsync(null!, false, "unused", 1, new(), default);
        Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(new())).Status);
        await Assert.ThrowsAsync<CrashSymbolException>(() => store.UploadConvertedAsync(null!, null!, "unused", default));
        Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(new())).Status);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task Should_expose_internal_health_during_migration_and_when_paused(string environment)
    {
        var migration = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using WebApplication app = CrashWorkerRegistration.BuildRun(true, builder =>
        {
            builder.Environment.EnvironmentName = environment;
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:Crashes:ConnectionString"] = "Host=127.0.0.1;Port=1;Database=graph_only",
                ["Crashes:Storage:Endpoint"] = "https://localhost:1",
                ["Crashes:Storage:AccessKeyId"] = "private-key",
                ["Crashes:Storage:SecretAccessKey"] = "private-secret"
            });
            builder.Services.Replace(ServiceDescriptor.Singleton<ICrashWorkerRuntime>(s => new Runtime(s.GetRequiredService<CrashWorkerState>()) { Migration = migration.Task }));
        });
        // Construct the complete production graph without connecting or executing native tools.
        _ = app.Services.GetRequiredService<CrashProcessor>();
        Assert.Same(app.Services.GetRequiredService<CrashWorkspace>(), app.Services.GetRequiredService<CrashWorkspace>());
        await app.StartAsync();
        using var http = new HttpClient { BaseAddress = new Uri("http://127.0.0.1:8080") };
        Assert.Equal("Healthy", await http.GetStringAsync("/alive"));
        using HttpResponseMessage unready = await http.GetAsync("/health");
        Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, unready.StatusCode);
        Assert.Equal("Unhealthy", await unready.Content.ReadAsStringAsync());
        migration.SetResult();
        CrashWorkerState state = app.Services.GetRequiredService<CrashWorkerState>();
        await UntilAsync(() => state.DatabaseReady && state.ToolsReady);
        Assert.Equal("Healthy", await http.GetStringAsync("/health"));
        await app.StopAsync();
    }

    [Fact]
    public async Task Should_keep_degraded_readiness_after_backoff_expires_until_a_successful_probe()
    {
        var clock = new FakeTimeProvider();
        var state = new CrashWorkerState(clock) { ToolsReady = true, StorageReady = true };
        state.Purged(state.DatabaseGeneration);
        var backoff = new CrashProcessingBackoff();
        var health = new CrashHealthCheck(state, backoff);
        backoff.Degrade(CrashFailureCode.AccessDenied, clock.GetUtcNow());
        clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(HealthStatus.Unhealthy, (await health.CheckHealthAsync(new())).Status);
        backoff.Clear();
        Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(new())).Status);
        backoff.Degrade(CrashFailureCode.ConfigurationInvalid, clock.GetUtcNow());
        CrashProcessingBackoffState configuration = backoff.State!;
        backoff.Recovered(configuration, CrashBackoffDependency.Tools);
        backoff.Recovered(configuration, CrashBackoffDependency.Unknown);
        Assert.Same(configuration, backoff.State);
    }

    [Fact]
    public async Task Should_clean_before_resuming_intake_and_keep_maintenance_alive_during_a_blocked_tool()
    {
        var clock = new FakeTimeProvider();
        var state = new CrashWorkerState(clock);
        var runtime = new Runtime(state);
        var queue = new Queue();
        string scratch = Path.Combine(Path.GetTempPath(), "host-crash-" + Guid.NewGuid().ToString("N"));
        var processor = new CrashProcessor(queue, new Objects(), new CrashWorkspace(new() { ScratchRoot = scratch }), new BlockedPipeline(), new(), new(), clock);
        var lease = new CrashLease(Guid.NewGuid(), Guid.NewGuid(), new("1.2.3/2000-01-01/11111111111111111111111111111111.zip", "etag", 1, clock.GetUtcNow()),
            1, 0, clock.GetUtcNow(), clock.GetUtcNow(), clock.GetUtcNow().AddDays(90), clock.GetUtcNow().AddMinutes(10));
        runtime.Process = async ct => { await processor.ProcessAsync(lease, ct); await Task.Delay(Timeout.Infinite, ct); };
        using var host = new CrashWorkerService(runtime, state, clock);
        await host.StartAsync(default);
        await UntilAsync(() => runtime.Processing > 0);
        Assert.Equal(new[] { "migrate", "cleanup", "validate" }, runtime.Events.Take(3));
        state.DatabaseFailed();
        runtime.FailCleanup = true;
        clock.Advance(TimeSpan.FromMinutes(1));
        await UntilAsync(() => runtime.Cleanups >= 2);
        Assert.False(state.DatabaseReady);
        runtime.FailCleanup = false;
        clock.Advance(TimeSpan.FromMinutes(1));
        await UntilAsync(() => state.DatabaseReady);
        Assert.True(state.Alive);
        Assert.Equal(1, runtime.Processing);
        Assert.True(runtime.Cleanups >= 3);
        Assert.True(queue.Renewals > 0);
        clock.Advance(TimeSpan.FromMinutes(6));
        await UntilAsync(() => queue.CompletionReason == CrashFailureCode.ToolTimeout);
        Assert.True(runtime.Cleanups >= 4);
        await host.StopAsync(default);
        if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
    }

    [Fact]
    public async Task Should_keep_paused_worker_healthy_without_discovery_or_claims()
    {
        var clock = new FakeTimeProvider();
        var state = new CrashWorkerState(clock) { Paused = true };
        var runtime = new Runtime(state);
        using var host = new CrashWorkerService(runtime, state, clock);
        await host.StartAsync(default);
        await UntilAsync(() => state.ToolsReady && state.DatabaseReady);
        clock.Advance(TimeSpan.FromMinutes(1));
        await UntilAsync(() => runtime.Cleanups >= 2);
        Assert.Equal(0, runtime.Processing);
        Assert.Equal(0, runtime.Discoveries);
        await host.StopAsync(default);
    }

    [Theory]
    [InlineData("------", new[] { 1, 2, 4, 8, 10, 10 })]
    [InlineData("---+--", new[] { 1, 2, 4, 1, 1, 2 })]
    [InlineData("--x--", new[] { 1, 2, 1, 1, 2 })]
    public async Task Should_slow_an_idle_discovery_poll_and_return_to_the_base_interval_on_a_new_report_or_a_storage_failure(
        string cycles, int[] minutes)
    {
        // Each cycle: '-' finds nothing, '+' queues a new report, 'x' fails to list the bucket.
        var clock = new DiscoveryClock();
        var state = new CrashWorkerState(clock);
        int cycle = 0;
        var runtime = new Runtime(state)
        {
            Discover = () =>
            {
                char outcome = cycles[Math.Min(cycle++, cycles.Length - 1)];
                state.StorageReady = outcome != 'x';
                clock.Discovered();
                return outcome == '+';
            }
        };
        using var host = new CrashWorkerService(runtime, state, clock);
        await host.StartAsync(default);
        // Intake waits a second at a time until the first purge and tool validation make it ready.
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3)))
        {
            while (clock.DiscoveryWaits.IsEmpty)
            {
                clock.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(5, timeout.Token);
            }
        }
        var waits = new List<TimeSpan>();
        while (waits.Count < minutes.Length)
        {
            await UntilAsync(() => !clock.DiscoveryWaits.IsEmpty);
            Assert.True(clock.DiscoveryWaits.TryDequeue(out TimeSpan wait));
            waits.Add(wait);
            clock.Advance(wait);
        }
        await host.StopAsync(default);
        Assert.Equal(minutes.Select(x => TimeSpan.FromMinutes(x)), waits);
    }

    private static async Task UntilAsync(Func<bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        while (!predicate()) await Task.Delay(5, timeout.Token);
    }

    private sealed class Runtime(CrashWorkerState state) : ICrashWorkerRuntime
    {
        public List<string> Events { get; } = [];
        public int Cleanups;
        public int Processing;
        public int Discoveries;
        public bool FailCleanup;
        public Func<CancellationToken, Task>? Process { get; set; }
        public Task Migration { get; init; } = Task.CompletedTask;
        public Task MigrateAsync(CancellationToken ct) { Events.Add("migrate"); return Migration.WaitAsync(ct); }
        public Task ValidateAsync(CancellationToken ct) { Events.Add("validate"); return Task.CompletedTask; }
        public Task CleanupAsync(CancellationToken ct)
        {
            Events.Add("cleanup");
            Interlocked.Increment(ref Cleanups);
            return FailCleanup ? Task.FromException(new IOException("private database error")) : Task.CompletedTask;
        }
        public Func<bool>? Discover { get; init; }
        public Task<bool> DiscoverAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref Discoveries);
            if (Discover is not null) return Task.FromResult(Discover());
            state.StorageReady = true;
            return Task.FromResult(false);
        }
        public Task ProcessOneAsync(CancellationToken ct)
        {
            Assert.True(state.IntakeReady);
            Interlocked.Increment(ref Processing);
            return Process?.Invoke(ct) ?? Task.Delay(Timeout.Infinite, ct);
        }
    }

    /// <summary>Records the wait the discovery loop asks for right after a cycle. A completed cycle continues on the
    /// same thread into that wait's timer, so a thread-local mark tells it apart from the other loops' timers.</summary>
    private sealed class DiscoveryClock : FakeTimeProvider
    {
#pragma warning disable IDE1006 // [ThreadStatic] fields take the t_ prefix, which a naming rule cannot select.
        [ThreadStatic] private static bool t_discovered;
#pragma warning restore IDE1006
        public ConcurrentQueue<TimeSpan> DiscoveryWaits { get; } = new();
        public void Discovered() => t_discovered = true;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (t_discovered)
            {
                t_discovered = false;
                DiscoveryWaits.Enqueue(dueTime);
            }
            return timer;
        }
    }

    private sealed class BlockedPipeline : ICrashAnalysisPipeline
    {
        public async Task<CrashAnalysis> AnalyzeAsync(StoredCrashObject source, CrashAttemptWorkspace workspace, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        }
    }
    private sealed class Queue : ICrashQueue
    {
        public int Renewals;
        public CrashFailureCode? CompletionReason;
        public Task<bool> DiscoverAsync(StoredCrashObject source, DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<CrashLease?> ClaimAsync(DateTimeOffset now, CancellationToken ct) => throw new NotSupportedException();
        public Task<bool> RenewAsync(CrashLease lease, DateTimeOffset now, CancellationToken ct) { Interlocked.Increment(ref Renewals); return Task.FromResult(true); }
        public Task<bool> CompleteAsync(CrashLease lease, CrashAttemptResult result, DateTimeOffset now, CancellationToken ct) { CompletionReason = result.Reason; return Task.FromResult(true); }
    }
    private sealed class Objects : ICrashObjectStore
    {
        public Task<CrashObjectPage> ListAsync(string prefix, string? delimiter, string? continuationToken, CancellationToken ct) => throw new NotSupportedException();
        public Task<StoredCrashObject?> HeadAsync(string key, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(StoredCrashObject expected, string destination, long maxBytes, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class Symbols : ICrashSymbolStore
    {
        public bool Available;
        public Task DownloadOriginalAsync(ModuleIdentity identity, bool pdb, string destination, long maxBytes, SymbolDownloadBudget budget, CancellationToken ct) =>
            Available ? Task.CompletedTask : Task.FromException(new CrashSymbolException(CrashFailureCode.StorageUnavailable));
        public Task<SymbolCacheMetadata?> DownloadConvertedAsync(ModuleIdentity identity, string cacheVersion, string destination, long maxBytes, SymbolDownloadBudget budget, CancellationToken ct) => throw new NotSupportedException();
        public Task UploadConvertedAsync(ModuleIdentity identity, SymbolCacheMetadata metadata, string source, CancellationToken ct) =>
            Task.FromException(new CrashSymbolException(CrashFailureCode.StorageUnavailable));
    }
    private sealed class Cursor : ICrashDiscoveryStore
    {
        public Task<DiscoveryCursor> LoadAsync(CancellationToken ct) => Task.FromResult(new DiscoveryCursor());
        public Task SaveAsync(DiscoveryCursor cursor, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class DiscoveryObjects(TimeProvider clock) : ICrashObjectStore
    {
        public bool Denied = true;
        public bool RejectedOnly;
        public Task<CrashObjectPage> ListAsync(string prefix, string? delimiter, string? continuationToken, CancellationToken ct) => Denied
            ? Task.FromException<CrashObjectPage>(new CrashStorageException(CrashFailureCode.AccessDenied))
            : Task.FromResult(new CrashObjectPage(RejectedOnly ? [new("invalid-key", "etag", 1, clock.GetUtcNow())] : [], [], null));
        public Task<StoredCrashObject?> HeadAsync(string key, CancellationToken ct) => throw new NotSupportedException();
        public Task DownloadAsync(StoredCrashObject expected, string destination, long maxBytes, CancellationToken ct) => throw new NotSupportedException();
    }
    private sealed class DiscoveryQueue : ICrashQueue
    {
        public int Discovered;
        public CrashLease? NextLease;
        public Task<bool> DiscoverAsync(StoredCrashObject source, DateTimeOffset now, CancellationToken ct) { Discovered++; return Task.FromResult(true); }
        public Task<CrashLease?> ClaimAsync(DateTimeOffset now, CancellationToken ct) { CrashLease? next = NextLease; NextLease = null; return Task.FromResult(next); }
        public Task<bool> RenewAsync(CrashLease lease, DateTimeOffset now, CancellationToken ct) => Task.FromResult(true);
        public Task<bool> CompleteAsync(CrashLease lease, CrashAttemptResult result, DateTimeOffset now, CancellationToken ct) => Task.FromResult(true);
    }
    private sealed class DeniedSymbolsPipeline : ICrashAnalysisPipeline
    {
        public Task<CrashAnalysis> AnalyzeAsync(StoredCrashObject source, CrashAttemptWorkspace workspace, CancellationToken ct) =>
            Task.FromException<CrashAnalysis>(new CrashSymbolException(CrashFailureCode.AccessDenied));
    }
}
