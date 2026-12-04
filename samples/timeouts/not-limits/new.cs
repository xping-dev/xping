using System;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace Acme.Gateway.Tests;

public class GatewayTests
{
    private readonly object _gate = new();
    private readonly HttpClient _client = new();
    private readonly CancellationTokenSource _fieldCts = new(TimeSpan.FromSeconds(50));
    private readonly CancellationTokenSource _constructorCts;
    private CancellationTokenSource _setUpCts;

    public GatewayTests()
    {
        _constructorCts = new CancellationTokenSource(10000);
    }

    [SetUp]
    public void SetUp()
    {
        _setUpCts = new CancellationTokenSource(20000);
        _setUpCts.CancelAfter(20000);
    }

    [Test]
    public void WaitsOnAMonitor()
    {
        lock (_gate)
        {
            Monitor.Wait(_gate, 10000);
            System.Threading.Monitor.Wait(_gate);
        }
    }

    [Test]
    public async Task ConfiguresTheClient()
    {
        _client.Timeout = TimeSpan.FromSeconds(300);
        var options = new GatewayOptions { RequestTimeout = TimeSpan.FromSeconds(300) };
        await Gateway.SendAsync(_client, options);
    }

    [Test]
    public void Sleeps()
    {
        Thread.Sleep(10000);
        Gateway.Ping();
    }

    [Test]
    public async Task UsesTheFixturesSources()
    {
        await Gateway.SendAsync(_fieldCts.Token);
        await Gateway.SendAsync(_constructorCts.Token);
        await Gateway.SendAsync(_setUpCts.Token);
    }
}
