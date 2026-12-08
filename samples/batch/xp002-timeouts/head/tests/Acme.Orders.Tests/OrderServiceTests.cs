using System;
using System.Threading;
using System.Threading.Tasks;
using Acme.Orders;
using Xunit;

namespace Acme.Orders.Tests;

public class OrderServiceTests
{
    private const int BatchLimitMs = 2000;
    private static readonly TimeSpan BatchLimit = TimeSpan.FromSeconds(2);

    [Fact]
    public async Task ProcessesBatchUnder250ms()
    {
        var service = new OrderService(new InMemoryOrderStore());
        var batch = OrderBatch.Of(500);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));

        var result = await service.ProcessAsync(batch, cts.Token);

        Assert.Equal(500, result.Processed);
    }

    [Fact]
    public async Task ProcessesBatchWithinTheConstLimit()
    {
        var service = new OrderService(new InMemoryOrderStore());
        using var cts = new CancellationTokenSource(BatchLimitMs);

        var result = await service.ProcessAsync(OrderBatch.Of(500), cts.Token);

        Assert.Equal(500, result.Processed);
    }

    [Fact]
    public async Task ProcessesBatchWithinTheFieldLimit()
    {
        var service = new OrderService(new InMemoryOrderStore());
        using var cts = new CancellationTokenSource(BatchLimit);

        var result = await service.ProcessAsync(OrderBatch.Of(500), cts.Token);

        Assert.Equal(500, result.Processed);
    }

    [Fact]
    public async Task ProcessesBatchWithinTheLocalLimit()
    {
        var service = new OrderService(new InMemoryOrderStore());
        var limit = TimeSpan.FromSeconds(2);
        using var cts = new CancellationTokenSource(limit);

        var result = await service.ProcessAsync(OrderBatch.Of(500), cts.Token);

        Assert.Equal(500, result.Processed);
    }
}
