using System;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Acme.Queue.Tests;

public class QueueWaitTests
{
    [Fact]
    public async Task WaitsWithTokensOnly()
    {
        var task = Queue.DrainAsync();
        using var cts = new CancellationTokenSource();
        await task.WaitAsync(CancellationToken.None);
        await task.WaitAsync(cts.Token);
        await task.WaitAsync(TestContext.Current.CancellationToken);
        task.Wait(default);
        task.Wait(default(CancellationToken));
    }

    [Fact]
    public async Task WaitsForNoTimeAtAll()
    {
        using var evt = new ManualResetEvent(false);
        var task = Queue.DrainAsync();
        Assert.True(evt.WaitOne(0));
        await task.WaitAsync(TimeSpan.Zero);
    }

    [Fact]
    public async Task WaitsWithAnUnknownLimit()
    {
        var refresh = AuthToken.RefreshAsync();
        await refresh.WaitAsync(AuthToken.RefreshTimeout);
    }

    [Fact]
    public async Task WaitsAsyncWithALimit()
    {
        var task = Queue.DrainAsync();
        using var gate = new SemaphoreSlim(1);
        using var cts = new CancellationTokenSource();
        await task.WaitAsync(TimeSpan.FromMilliseconds(250));
        await gate.WaitAsync(500, cts.Token);
        await task.WaitAsync(TimeSpan.FromSeconds(1), TimeProvider.System).ConfigureAwait(false);
    }

    [Fact]
    public void WaitsWithDeclaredArguments()
    {
        var task = Queue.DrainAsync();
        CancellationToken stop = CancellationToken.None;
        TimeSpan limit = Settings.DrainLimit;
        task.Wait(stop);
        task.Wait(limit);
    }

    [Fact]
    public void WaitsBlocking()
    {
        var task = Queue.DrainAsync();
        using var gate = new SemaphoreSlim(1);
        using var evt = new ManualResetEvent(false);
        Assert.True(task.Wait(250));
        Assert.True(gate.Wait(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken));
        Assert.True(evt.WaitOne(1000));
        Assert.True(evt.WaitOne(1000, false));
    }

    [Fact]
    public void WaitsForMany()
    {
        Task[] tasks = [Queue.DrainAsync(), Queue.DrainAsync()];
        Task first = tasks[0];
        Task second = tasks[1];
        WaitHandle[] handles = [new ManualResetEvent(false)];
        Assert.True(Task.WaitAll(tasks, 1000));
        Task.WaitAll(first, second);
        Assert.NotEqual(-1, Task.WaitAny(tasks, TimeSpan.FromSeconds(1)));
        Assert.True(WaitHandle.WaitAll(handles, 1000));
        Assert.NotEqual(WaitHandle.WaitTimeout, WaitHandle.WaitAny(handles, 500, false));
    }
}
