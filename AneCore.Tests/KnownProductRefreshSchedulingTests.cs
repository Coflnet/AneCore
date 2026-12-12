using System.Diagnostics;
using System.Threading.Channels;
using Coflnet.Ane.KnownProducts;

namespace AneCore.Tests;

public class KnownProductRefreshSchedulingTests
{
    [Test]
    public async Task DefaultStart_StillReadsImmediately()
    {
        var store = new SignalingStore();
        using var catalog = new KnownProductCatalog(store, refreshInterval: TimeSpan.FromMinutes(1));
        catalog.StartPeriodicRefresh();
        await store.Reads.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Test]
    public async Task AlreadyRefreshed_DeferredStart_WaitsForIntervalAndCannotStartADuplicateTimer()
    {
        var store = new SignalingStore();
        using var catalog = new KnownProductCatalog(store, refreshInterval: TimeSpan.FromMilliseconds(150));
        await catalog.RefreshAsync();
        await store.Reads.Reader.ReadAsync();
        var started = Stopwatch.GetTimestamp();
        catalog.StartPeriodicRefresh(refreshImmediately: false);
        catalog.StartPeriodicRefresh(); // already started: must not schedule a second immediate read
        var readAt = await store.Reads.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(Stopwatch.GetElapsedTime(started, readAt), Is.GreaterThanOrEqualTo(TimeSpan.FromMilliseconds(125)));
    }

    [Test]
    public async Task BusyRefresh_DropsTimerReadButKeepsExplicitRefresh()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var store = new SignalingStore { Gate = gate.Task };
        using var catalog = new KnownProductCatalog(store, refreshInterval: TimeSpan.FromMinutes(1));
        var slow = catalog.RefreshAsync();
        await store.Reads.Reader.ReadAsync();
        catalog.StartPeriodicRefresh();
        await Task.Delay(150); // The immediate timer fires while the first read is in progress.
        var manual = catalog.RefreshAsync();
        Assert.That(manual.IsCompleted, Is.False);
        gate.SetResult();
        await Task.WhenAll(slow, manual).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.That(store.Reads.Reader.Count, Is.EqualTo(1), "only the explicit refresh should queue");
    }

    private sealed class SignalingStore : IKnownProductStore
    {
        public readonly Channel<long> Reads = Channel.CreateUnbounded<long>();
        public Task Gate { get; init; } = Task.CompletedTask;
        public async Task<IReadOnlyList<KnownProduct>> GetAllAsync()
        {
            Reads.Writer.TryWrite(Stopwatch.GetTimestamp());
            await Gate;
            return [];
        }
        public Task InitializeAsync() => Task.CompletedTask;
        public Task<KnownProduct?> GetAsync(string id) => Task.FromResult<KnownProduct?>(null);
        public Task UpsertAsync(KnownProduct product) => throw new NotSupportedException();
        public Task DeleteAsync(string id) => throw new NotSupportedException();
    }
}
