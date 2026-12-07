using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Acme.Sync.Tests;

public class HelperTests
{
    [Fact]
    public async Task RunsWithinALimit()
    {
        await RunWithin(TimeSpan.FromSeconds(2), () => Sync.RunAsync());
    }

    [Fact]
    public async Task CallsTheHelperTwice()
    {
        await RunWithin(TimeSpan.FromMilliseconds(250), () => Sync.RunAsync());
        await RunWithin(TimeSpan.FromSeconds(10), () => Sync.FlushAsync());
    }

    [Fact]
    public async Task PassesALocalNamedLikeTheHelpersLocal()
    {
        var limit = TimeSpan.FromSeconds(2);
        await RunWithLocal(limit, () => Sync.RunAsync());
    }

    [Fact]
    public async Task UsesAParamsHelper()
    {
        await RunAll(2000, 5000);
    }

    [Fact]
    public async Task UsesANestedHelper()
    {
        await Outer();
    }

    [Fact]
    public void AssertsElapsedInAHelper()
    {
        var sw = Stopwatch.StartNew();
        Sync.Run();
        AssertFasterThan(sw.ElapsedMilliseconds, 2000);
    }

    private static async Task RunWithin(TimeSpan limit, Func<Task> work)
    {
        using var cts = new CancellationTokenSource(limit);
        await work().WaitAsync(cts.Token);
    }

    private static async Task RunWithLocal(TimeSpan timeout, Func<Task> work)
    {
        var limit = TimeSpan.FromSeconds(30);
        using var cts = new CancellationTokenSource(timeout);
        await work().WaitAsync(cts.Token);
    }

    private static async Task RunAll(params int[] limits)
    {
        using var cts = new CancellationTokenSource(limits);
        await Sync.RunAsync(cts.Token);
    }

    private static Task Outer() => Inner();

    private static async Task Inner()
    {
        using var cts = new CancellationTokenSource(2000);
        await Sync.RunAsync(cts.Token);
    }

    private static void AssertFasterThan(long elapsedMs, long maxMs)
    {
        Assert.True(elapsedMs < maxMs);
    }
}
