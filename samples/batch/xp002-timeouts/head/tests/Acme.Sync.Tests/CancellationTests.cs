using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Acme.Sync.Tests;

[TestClass]
public class SyncTests
{
    [TestMethod]
    public async Task SyncsWithANamedDelay()
    {
        using var cts = new CancellationTokenSource(delay: TimeSpan.FromSeconds(2));
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithTheLongestDelay()
    {
        using var cts = new CancellationTokenSource(TestTimeout.Infinite);
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithinMilliseconds()
    {
        using var cts = new CancellationTokenSource(2000);
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithinATimeSpan()
    {
        using var cts = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(2));
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsOnAFakeClock()
    {
        var clock = new FakeTimeProvider();
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2), clock);
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithATargetTypedSource()
    {
        using CancellationTokenSource cts = new(2000);
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithinALaterLimit()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(-1);
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithALimitThatIsRemoved()
    {
        using var cts = new CancellationTokenSource();
        await Syncer.RunAsync(cts.Token);
    }

    [TestMethod]
    public async Task SyncsWithALinkedSource()
    {
        using var outer = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(outer.Token);
        linked.CancelAfter(TimeSpan.FromSeconds(10));
        await Syncer.RunAsync(linked.Token);
    }
}
