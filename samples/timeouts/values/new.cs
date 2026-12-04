using System;
using System.Threading;
using System.Threading.Tasks;
using FluentAssertions.Extensions;
using Xunit;

namespace Acme.Values.Tests;

public class LimitsBase
{
    protected virtual TimeSpan Limit => TimeSpan.FromSeconds(1);
}

public class ValueTests : LimitsBase
{
    private const int Ms = 2000;
    private const double QuarterOf = 8001.0;
    private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(Ms);
    private readonly int _assigned = 2000;
    private static int Arrow => 3000;
    private static int Returned { get { return 4000; } }
    private static TimeSpan Auto { get; } = TimeSpan.FromSeconds(10);
    private readonly int _instance = 5000;
    private const int CycleA = CycleB;
    private const int CycleB = CycleA;

    protected override TimeSpan Limit => TimeSpan.FromSeconds(2);

    public ValueTests()
    {
        _assigned = 500;
    }

    [Fact]
    public void FoldsNumbers()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(250);
        cts.CancelAfter(0x100);
        cts.CancelAfter(int.MaxValue);
        cts.CancelAfter(Int32.MaxValue);
        cts.CancelAfter(+250);
        cts.CancelAfter((250));
        cts.CancelAfter((int)250.9);
        cts.CancelAfter(2 * 1000);
        cts.CancelAfter(1000 + 500 - 250);
        cts.CancelAfter(7 / 2);
        cts.CancelAfter(TimeSpan.FromMilliseconds(QuarterOf / 4));
        cts.CancelAfter((int)TimeSpan.FromSeconds(1).TotalMilliseconds);
        cts.CancelAfter((int)TimeSpan.FromMinutes(1).TotalSeconds);
        cts.CancelAfter((int)(TimeSpan.FromMilliseconds(1).Ticks / 10));
    }

    [Fact]
    public void FoldsTimeSpans()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromDays(1));
        cts.CancelAfter(TimeSpan.FromHours(1));
        cts.CancelAfter(TimeSpan.FromMinutes(1));
        cts.CancelAfter(TimeSpan.FromSeconds(1.5));
        cts.CancelAfter(TimeSpan.FromMilliseconds(250));
        cts.CancelAfter(TimeSpan.FromMicroseconds(250_000));
        cts.CancelAfter(TimeSpan.FromTicks(10_000));
        cts.CancelAfter(TimeSpan.FromTicks(5));
        cts.CancelAfter(TimeSpan.FromSeconds(1, 500));
        cts.CancelAfter(TimeSpan.FromMinutes(minutes: 1, seconds: 30));
        cts.CancelAfter(TimeSpan.FromHours(0, milliseconds: 250));
        cts.CancelAfter(new TimeSpan(10_000_000));
        cts.CancelAfter(new TimeSpan(0, 0, 2));
        cts.CancelAfter(new TimeSpan(0, 0, 0, 2));
        cts.CancelAfter(new TimeSpan(0, 0, 0, 1, 500));
        cts.CancelAfter(new TimeSpan(0, 0, 0, 0, 1, 500));
        cts.CancelAfter(TimeSpan.Zero);
    }

    [Fact]
    public void FoldsExtensionsAndArithmetic()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(250.Milliseconds());
        cts.CancelAfter(2.Seconds());
        cts.CancelAfter(1.Minutes());
        cts.CancelAfter(1.Hours());
        cts.CancelAfter(1.Days());
        cts.CancelAfter(10_000.Ticks());
        cts.CancelAfter(TimeSpan.FromSeconds(1) * 2);
        cts.CancelAfter(2 * TimeSpan.FromSeconds(1));
        cts.CancelAfter(TimeSpan.FromSeconds(1) + TimeSpan.FromMilliseconds(500));
        cts.CancelAfter(TimeSpan.FromSeconds(1) - TimeSpan.FromMilliseconds(250));
        cts.CancelAfter(TimeSpan.FromSeconds(1) / 4);
    }

    [Fact]
    public void FoldsInfiniteNames()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(Timeout.Infinite);
        cts.CancelAfter(Timeout.InfiniteTimeSpan);
        cts.CancelAfter(System.Threading.Timeout.Infinite);
        cts.CancelAfter(global::System.Threading.Timeout.InfiniteTimeSpan);
        cts.CancelAfter(-1);
        cts.CancelAfter(TimeSpan.FromMilliseconds(-1));
    }

    [Fact]
    public void LeavesOthersUnresolved()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.Parse("00:00:01"));
        cts.CancelAfter(LimitFor("import"));
        cts.CancelAfter(int.Parse("250"));
        cts.CancelAfter(TimeSpan.FromSeconds(TimeSpan.Zero));
        cts.CancelAfter((int)TimeSpan.FromSeconds(1));
        cts.CancelAfter(1 / 0);
    }

    [Fact]
    public void FoldsLocals()
    {
        using var cts = new CancellationTokenSource();
        var plain = 250;
        const int constant = 500;
        var derived = TimeSpan.FromMilliseconds(plain + constant);
        double real = 7;
        int truncated = 7;
        var written = 250;
        written = 500;
        cts.CancelAfter(plain);
        cts.CancelAfter(constant);
        cts.CancelAfter(derived);
        cts.CancelAfter(TimeSpan.FromMilliseconds(real / 2));
        cts.CancelAfter(truncated / 2);
        cts.CancelAfter(written);
    }

    [Fact]
    public void FoldsMembers()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(Ms);
        cts.CancelAfter(Short);
        cts.CancelAfter(Arrow);
        cts.CancelAfter(Returned);
        cts.CancelAfter(Auto);
        cts.CancelAfter(this._instance);
        cts.CancelAfter(Defaults.Timeout);
        cts.CancelAfter(_assigned);
        cts.CancelAfter(Limit);
        cts.CancelAfter(Settings.Timeout);
        cts.CancelAfter(CycleA);
    }

    [Theory]
    [InlineData(250)]
    public void LeavesATheoryParameterUnresolved(int Ms)
    {
        using var cts = new CancellationTokenSource(Ms);
        Syncer.Run(cts.Token);
    }

    [Fact]
    public void JudgesZeroAndNegatives()
    {
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(0);
        cts.CancelAfter(-0.0 * 1);
        cts.CancelAfter(-5);
        cts.CancelAfter(TimeSpan.FromSeconds(-1));
    }

    private static TimeSpan LimitFor(string name) => TimeSpan.FromSeconds(name.Length);
}

internal static class Defaults
{
    public const int Timeout = 7500;
}
