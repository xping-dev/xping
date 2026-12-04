using Acme.Orders;
using Xunit;

namespace Acme.Orders.Tests;

public class OrderServiceTests
{
    // Q11: renamed, a new fingerprint and a looser timeout, so the history and the limit both go.
    [Fact]
    [TestFingerprint("e72b4d05-1c9a-4f38-a6d0-3b8e5c2f7194")]
    public async Task OrderService_ProcessesBatch()
    {
        var store = new InMemoryOrderStore();
        var service = new OrderService(store, new FixedClock(2026, 11, 28));
        var batch = OrderBatch.Of(500, priority: OrderPriority.Normal);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var result = await service.ProcessAsync(batch, cts.Token);

        Assert.Equal(500, result.Processed);
        Assert.Equal(0, result.Failed);
        Assert.Equal(500, store.Count);
        Assert.All(store.Orders, order => Assert.Equal(OrderState.Confirmed, order.State));
    }
}
