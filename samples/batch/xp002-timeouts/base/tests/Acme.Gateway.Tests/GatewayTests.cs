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
    private readonly CancellationTokenSource _fieldCts = new(TimeSpan.FromSeconds(5));
    private readonly CancellationTokenSource _constructorCts;
    private CancellationTokenSource _setUpCts;

    public GatewayTests()
    {
        _constructorCts = new CancellationTokenSource(1000);
    }

    [SetUp]
    public void SetUp()
    {
        _setUpCts = new CancellationTokenSource(2000);
        _setUpCts.CancelAfter(2000);
    }

    [Test]
    public void WaitsOnAMonitor()
    {
        lock (_gate)
        {
            Monitor.Wait(_gate, 1000);
            System.Threading.Monitor.Wait(_gate);
        }
    }

    [Test]
    public async Task ConfiguresTheClient()
    {
        _client.Timeout = TimeSpan.FromSeconds(30);
        var options = new GatewayOptions { RequestTimeout = TimeSpan.FromSeconds(30) };
        await Gateway.SendAsync(_client, options);
    }

    [Test]
    public void Sleeps()
    {
        Thread.Sleep(1000);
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
