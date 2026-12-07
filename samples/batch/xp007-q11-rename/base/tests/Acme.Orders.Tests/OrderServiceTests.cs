using Acme.Orders;
using Xunit;

namespace Acme.Orders.Tests;

public class OrderServiceTests
{
    [Fact]
    [TestFingerprint("9a3c7e10-4b2f-4d6a-b815-e0c2d7f4a913")]
    public async Task OrderService_ProcessesBatch_Under250ms()
    {
        var store = new InMemoryOrderStore();
        var service = new OrderService(store, new FixedClock(2026, 11, 28));
        var batch = OrderBatch.Of(500, priority: OrderPriority.Normal);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        var result = await service.ProcessAsync(batch, cts.Token);

        Assert.Equal(500, result.Processed);
        Assert.Equal(0, result.Failed);
        Assert.Equal(500, store.Count);
        Assert.All(store.Orders, order => Assert.Equal(OrderState.Confirmed, order.State));
    }
}
