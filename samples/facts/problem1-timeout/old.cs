using Acme.Orders;
using Xunit;

namespace Acme.Orders.Tests;

public class OrderServiceTests
{
    [Fact]
    public async Task OrderService_ProcessesBatch_Under250ms()
    {
        var service = new OrderService(new InMemoryOrderStore());
        var batch = OrderBatch.Of(500);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(250));

        var result = await service.ProcessAsync(batch, cts.Token);

        Assert.Equal(500, result.Processed);
    }
}
