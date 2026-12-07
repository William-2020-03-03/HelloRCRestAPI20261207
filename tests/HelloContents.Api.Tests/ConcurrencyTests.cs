using HelloContents.Api.Options;
using HelloContents.Api.RateLimiting;
using HelloContents.Api.Services;
using Microsoft.Extensions.Options;
using Xunit;

namespace HelloContents.Api.Tests;

public sealed class ConcurrencyTests
{
    [Fact]
    public async Task Separate_resources_do_not_block_each_other_and_faults_release_slots()
    {
        var options = new FetchOptions();
        options.Resources["obligations"].ConcurrencyLimit = 1;
        using var gate = new DownstreamTaskGate(Microsoft.Extensions.Options.Options.Create(options));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = gate.RunAsync("obligations", async () =>
        {
            await release.Task;
            return 1;
        }, default);
        var second = gate.RunAsync("obligations", () =>
        {
            return Task.FromResult(2);
        }, default);
        Assert.False(second.IsCompleted);
        Assert.Equal(3, await gate.RunAsync("alerts", () =>
        {
            return Task.FromResult(3);
        }, default));
        release.SetResult();
        await Task.WhenAll(first, second);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
        {
            return gate.RunAsync<int>("obligations", () =>
            {
                throw new InvalidOperationException();
            }, default);
        });
        Assert.Equal(4, await gate.RunAsync("obligations", () =>
        {
            return Task.FromResult(4);
        }, default));
    }

    [Fact]
    public async Task Sliding_window_expires_old_requests()
    {
        var clock = new ManualClock();
        var store = new MemoryFrequencyStore(clock);
        Assert.Equal(1, await store.IncrementAsync("a", TimeSpan.FromSeconds(60)));
        Assert.Equal(2, await store.IncrementAsync("a", TimeSpan.FromSeconds(60)));
        clock.Now = clock.Now.AddSeconds(60);
        Assert.Equal(1, await store.IncrementAsync("a", TimeSpan.FromSeconds(60)));
        Assert.Equal(1, await store.IncrementAsync("b", TimeSpan.FromSeconds(60)));
    }

    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow()
        {
            return Now;
        }
    }
}
