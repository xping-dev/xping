// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Timeouts;

/// <summary>The timeout extractor's rules (Spec 014 §4–§7, §11), one case at a time.</summary>
public sealed class TimeoutExtractorTests
{
    private static readonly TimeoutValue Unresolved = new() { Kind = TimeoutValueKind.Unresolved };
    private static readonly TimeoutValue Infinite = new() { Kind = TimeoutValueKind.Infinite };

    [Theory]
    [InlineData("250", 250)]
    [InlineData("250L", 250)]
    [InlineData("0x100", 256)]
    [InlineData("int.MaxValue", 2147483647)]
    [InlineData("Int32.MaxValue", 2147483647)]
    [InlineData("+250", 250)]
    [InlineData("(250)", 250)]
    [InlineData("(int)250.9", 250)]
    [InlineData("(int)-250.9 * -1", 250)]
    [InlineData("2 * 1000", 2000)]
    [InlineData("1000 + 500 - 250", 1250)]
    [InlineData("7 / 2", 3)]
    [InlineData("TimeSpan.FromMilliseconds(7.0 / 2)", 3.5)]
    [InlineData("TimeSpan.FromDays(1)", 86_400_000)]
    [InlineData("TimeSpan.FromHours(1)", 3_600_000)]
    [InlineData("TimeSpan.FromMinutes(1)", 60_000)]
    [InlineData("TimeSpan.FromSeconds(1.5)", 1500)]
    [InlineData("TimeSpan.FromMilliseconds(250)", 250)]
    [InlineData("TimeSpan.FromMicroseconds(250_000)", 250)]
    [InlineData("TimeSpan.FromTicks(10_000)", 1)]
    [InlineData("TimeSpan.FromTicks(5)", 0.0005)]
    [InlineData("TimeSpan.FromSeconds(1, 500)", 1500)]
    [InlineData("TimeSpan.FromMinutes(minutes: 1, seconds: 30)", 90_000)]
    [InlineData("TimeSpan.FromHours(0, milliseconds: 250)", 250)]
    [InlineData("TimeSpan.FromSeconds(value: 2)", 2000)]
    [InlineData("System.TimeSpan.FromSeconds(2)", 2000)]
    [InlineData("new TimeSpan(10_000_000)", 1000)]
    [InlineData("new TimeSpan(0, 0, 2)", 2000)]
    [InlineData("new TimeSpan(1, 0, 0, 0)", 86_400_000)]
    [InlineData("new TimeSpan(0, 0, 0, 1, 500)", 1500)]
    [InlineData("new TimeSpan(0, 0, 0, 0, 1, 500)", 1.5)]
    [InlineData("TimeSpan.Zero", 0)]
    [InlineData("250.Milliseconds()", 250)]
    [InlineData("2.Seconds()", 2000)]
    [InlineData("1.Minutes()", 60_000)]
    [InlineData("1.Hours()", 3_600_000)]
    [InlineData("1.Days()", 86_400_000)]
    [InlineData("10_000.Ticks()", 1)]
    [InlineData("TimeSpan.FromSeconds(1) * 2", 2000)]
    [InlineData("2 * TimeSpan.FromSeconds(1)", 2000)]
    [InlineData("TimeSpan.FromSeconds(1) + TimeSpan.FromMilliseconds(500)", 1500)]
    [InlineData("TimeSpan.FromSeconds(1) - TimeSpan.FromMilliseconds(250)", 750)]
    [InlineData("TimeSpan.FromSeconds(1) / 4", 250)]
    [InlineData("(int)TimeSpan.FromSeconds(1).TotalMilliseconds", 1000)]
    [InlineData("(int)TimeSpan.FromMinutes(1).TotalSeconds", 60)]
    [InlineData("TimeSpan.FromMinutes(TimeSpan.FromHours(2).TotalMinutes)", 7_200_000)]
    [InlineData("TimeSpan.FromHours(TimeSpan.FromDays(1).TotalHours)", 86_400_000)]
    [InlineData("TimeSpan.FromDays(TimeSpan.FromDays(2).TotalDays)", 172_800_000)]
    [InlineData("TimeSpan.FromMicroseconds(TimeSpan.FromMilliseconds(3).TotalMicroseconds)", 3)]
    [InlineData("(int)(TimeSpan.FromMilliseconds(1).Ticks / 10)", 1000)]
    public void EveryTimeSpanFormFoldsToMilliseconds(string expression, double ms) =>
        Assert.Equal(new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = ms }, Cts(expression));

    [Theory]
    [InlineData("TimeSpan.Parse(\"00:00:01\")")]
    [InlineData("int.Parse(\"250\")")]
    [InlineData("TimeSpan.FromSeconds(TimeSpan.Zero)")]
    [InlineData("(int)TimeSpan.FromSeconds(1)")]
    [InlineData("1 / 0")]
    [InlineData("TimeSpan.FromSeconds(1, 2, 3, 4)")]
    [InlineData("TimeSpan.FromSeconds(hours: 1)")]
    [InlineData("new TimeSpan(1, 2)")]
    [InlineData("TimeSpan.FromSeconds(double.MaxValue) * 2")]
    public void AnythingElseIsUnresolved(string expression) => Assert.Equal(Unresolved, Cts(expression));

    [Fact]
    public void SameFileConstantsFoldAndOthersAreUnresolved()
    {
        const string members = """
            private const int Ms = 250;
            private static readonly TimeSpan Short = TimeSpan.FromMilliseconds(Ms * 2);
            private static int Arrow => 300;
            private static int Returned { get { return 400; } }
            private static TimeSpan Auto { get; } = TimeSpan.FromSeconds(1);
            private readonly int _instance = 600;
            private static int Mutable = 700;
            private const double Real = 7;
            """;
        string source = TimeoutHarness.XUnit(
            """
            using var cts = new CancellationTokenSource();
            var local = 100;
            const int constant = 200;
            int truncated = 7;
            cts.CancelAfter(local);
            cts.CancelAfter(constant);
            cts.CancelAfter(Ms);
            cts.CancelAfter(Short);
            cts.CancelAfter(Arrow);
            cts.CancelAfter(Returned);
            cts.CancelAfter(Auto);
            cts.CancelAfter(this._instance);
            cts.CancelAfter(Defaults.Timeout);
            cts.CancelAfter(TimeSpan.FromMilliseconds(Real / 2));
            cts.CancelAfter(truncated / 2);
            cts.CancelAfter(Mutable);
            cts.CancelAfter(Settings.Timeout);
            """,
            members + "\n}\n\ninternal static class Defaults\n{\n    public const int Timeout = 750;");

        Assert.Equal(
            [Declared(100), Declared(200), Declared(250), Declared(500), Declared(300), Declared(400), Declared(1000), Declared(600), Declared(750), Declared(3.5), Declared(3), Unresolved, Unresolved],
            TimeoutHarness.Single(source).Select(t => t.Value));
    }

    [Fact]
    public void ATheoryParameterNamedLikeAConstIsUnresolved()
    {
        string source = TimeoutHarness.XUnit("using var cts = new CancellationTokenSource(Ms);", "private const int Ms = 250;", attribute: "Theory")
            .Replace("Syncs()", "Syncs(int Ms)", StringComparison.Ordinal);
        Assert.Equal(Unresolved, TimeoutHarness.One(source).Value);
    }

    [Fact]
    public void AFieldAssignedOutsideItsDeclarationIsUnresolved()
    {
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit(
            "using var cts = new CancellationTokenSource(_limit);",
            "private readonly int _limit = 250;\n public SyncTests() { _limit = 500; }")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit(
            "using var cts = new CancellationTokenSource(Limit);",
            "private static TimeSpan Limit { get; } = TimeSpan.FromSeconds(1);\n static SyncTests() { SyncTests.Limit = TimeSpan.Zero; }")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit(
            "var limit = 250; limit++; using var cts = new CancellationTokenSource(limit);")).Value);
    }

    [Fact]
    public void ACycleIsUnresolved()
    {
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit(
            "using var cts = new CancellationTokenSource(A);",
            "private const int A = B;\n private const int B = A;")).Value);

        // Nine names in a row are one too many.
        string chain = string.Join("\n", Enumerable.Range(1, 9).Select(i => $"private const int N{i} = {(i == 9 ? "250" : "N" + (i + 1))};"));
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit("using var cts = new CancellationTokenSource(N1);", chain)).Value);
        Assert.Equal(Declared(250), TimeoutHarness.One(TimeoutHarness.XUnit("using var cts = new CancellationTokenSource(N2);", chain)).Value);
    }

    [Fact]
    public void AVirtualPropertyIsUnresolved()
    {
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit(
            "using var cts = new CancellationTokenSource(Limit);",
            "protected virtual TimeSpan Limit => TimeSpan.FromSeconds(1);")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit(
            "using var cts = new CancellationTokenSource(Limit);",
            "protected override TimeSpan Limit => TimeSpan.FromSeconds(1);")).Value);
    }

    [Fact]
    public void NamedPropertyArgumentsOnAnAttributeAreIgnored()
    {
        TimeoutFact fact = TimeoutHarness.One(MSTest("[Timeout(250, CooperativeCancellation = true)]"));
        Assert.Equal("frameworkAttribute", fact.Source);
        Assert.Equal(Declared(250), fact.Value);
        Assert.Equal("Timeout(250, CooperativeCancellation = true)", fact.Text);
    }

    [Fact]
    public void ZeroIsADeclaredLimitForWaits()
    {
        Assert.Equal(Declared(0), TimeoutHarness.One(TimeoutHarness.XUnit("Assert.True(evt.WaitOne(0));")).Value);
        Assert.Equal(Declared(0), TimeoutHarness.One(TimeoutHarness.XUnit("await task.WaitAsync(TimeSpan.Zero);")).Value);
    }

    [Fact]
    public void InfiniteValuesFollowTheirApi()
    {
        // The BCL: -1 only.
        Assert.Equal(Infinite, Cts("Timeout.Infinite"));
        Assert.Equal(Infinite, Cts("Timeout.InfiniteTimeSpan"));
        Assert.Equal(Infinite, Cts("-1"));
        Assert.Equal(Declared(2147483647), Cts("TestTimeout.Infinite"));

        // xUnit and NUnit: zero or less.
        Assert.Equal(Infinite, TimeoutHarness.One(TimeoutHarness.XUnit("await Task.Yield();", attribute: "Fact(Timeout = 0)")).Value);
        Assert.Equal(Infinite, TimeoutHarness.One(TimeoutHarness.XUnit("await Task.Yield();", attribute: "Fact(Timeout = Timeout.Infinite)")).Value);
        Assert.Equal(Infinite, TimeoutHarness.One(NUnit("[Timeout(0)]")).Value);
        Assert.Equal(Infinite, TimeoutHarness.One(NUnit("[CancelAfter(-5)]")).Value);

        // MSTest: TestTimeout.Infinite; zero or less falls back to the run settings.
        Assert.Equal(Infinite, TimeoutHarness.One(MSTest("[Timeout(TestTimeout.Infinite)]")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(MSTest("[Timeout(0)]")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(MSTest("[Timeout(Timeout.Infinite)]")).Value);
    }

    [Fact]
    public void ANegativeValueIsUnresolved()
    {
        Assert.Equal(Unresolved, Cts("-5"));
        Assert.Equal(Unresolved, Cts("TimeSpan.FromSeconds(-1)"));
        Assert.Equal(Declared(0), Cts("-0.0 * 1"));
    }

    [Fact]
    public void NamedArgumentsBindByEveryOverloadsName()
    {
        Assert.Equal(Declared(250), Cts("millisecondsDelay: 250"));
        Assert.Equal(Declared(2000), Cts("delay: TimeSpan.FromSeconds(2)"));
        Assert.Equal(Declared(250), TimeoutHarness.One(TimeoutHarness.XUnit("await task.WaitAsync(timeout: TimeSpan.FromMilliseconds(250));")).Value);
        Assert.Equal(Declared(250), TimeoutHarness.One(TimeoutHarness.XUnit("await gate.WaitAsync(cancellationToken: ct, millisecondsTimeout: 250);")).Value);
        Assert.Equal(Declared(250), TimeoutHarness.One(TimeoutHarness.XUnit("await task.WaitAsync(TimeSpan.FromMilliseconds(250), timeProvider: clock, cancellationToken: ct);")).Value);

        // A name no overload has doesn't bind.
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("using var cts = new CancellationTokenSource(timeout: 250);")));
    }

    [Fact]
    public void MonitorWaitIsNotATimeout()
    {
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("Monitor.Wait(gate, 1000);")));
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("System.Threading.Monitor.Wait(gate);")));
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("global::System.Threading.Monitor.Wait(gate, 1000);")));
        Assert.Equal(Declared(1000), TimeoutHarness.One(TimeoutHarness.XUnit("Assert.True(gate.Wait(1000));")).Value);
    }

    [Fact]
    public void ATokenArgumentIsNotATimeout()
    {
        string[] tokens =
        [
            "CancellationToken.None",
            "System.Threading.CancellationToken.None",
            "default",
            "default(CancellationToken)",
            "cts.Token",
            "TestContext.Current.CancellationToken",
            "ct",
            "stop",
        ];
        foreach (string token in tokens)
        {
            string source = TimeoutHarness.XUnit($"CancellationToken stop = cts.Token; await task.WaitAsync({token}); task.Wait({token});");
            Assert.True(TimeoutHarness.Single(source).Count == 0, token);
        }
    }

    [Fact]
    public void AnUnknownWaitArgumentIsUnresolved()
    {
        TimeoutFact fact = TimeoutHarness.One(TimeoutHarness.XUnit("await importer.ImportAsync().WaitAsync(Settings.ImportTimeout);"));
        Assert.Equal("waitAsync", fact.Source);
        Assert.Equal(Unresolved, fact.Value);
        Assert.Equal("WaitAsync(Settings.ImportTimeout)", fact.Text);

        // A declared limit type wins over a token-like name.
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit("TimeSpan refreshToken = Limits.Refresh; task.Wait(refreshToken);")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit("Assert.True(evt.WaitOne(cts.Token));")).Value);
    }

    [Fact]
    public void WaitAllWithTasksOnlyIsNothing()
    {
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("Task.WaitAll(first, second);")));
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("Task.WaitAll(tasks);")));
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("Task.WaitAny(tasks, cts.Token);")));

        TimeoutFact fact = TimeoutHarness.One(TimeoutHarness.XUnit("System.Threading.Tasks.Task.WaitAll(tasks, 1000);"));
        Assert.Equal("wait", fact.Source);
        Assert.Equal(Declared(1000), fact.Value);
        Assert.Equal("Task.WaitAll(tasks, 1000)", fact.Text);
    }

    [Fact]
    public void AWaitAllLimitWithALimitTypeIsUnresolvedWhenItDoesNotFold()
    {
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit("TimeSpan limit = Settings.Limit; Task.WaitAll(tasks, limit);")).Value);
        Assert.Equal(Unresolved, TimeoutHarness.One(TimeoutHarness.XUnit("int limit = Settings.Limit; WaitHandle.WaitAny(handles, limit);")).Value);
        Assert.Empty(TimeoutHarness.Single(TimeoutHarness.XUnit("Task.WaitAll(tasks, Settings.Limit);")));
    }

    [Fact]
    public void AClassTimeoutAppliesUnlessTheMethodHasItsOwn()
    {
        const string source = """
            using NUnit.Framework;

            namespace Acme.Tests;

            [Timeout(5000), CancelAfter(9000)]
            public class SyncTests
            {
                [Test]
                public void Inherits() => Syncer.Run();

                [Test, Timeout(250)]
                public void Overrides() => Syncer.Run();

                [Test, MaxTime(100)]
                public void AddsItsOwn() => Syncer.Run();
            }

            [MaxTime(100)]
            public class OtherTests
            {
                [Test]
                public void IgnoresAClassMaxTime() => Syncer.Run();
            }
            """;
        Dictionary<string, IReadOnlyList<TimeoutFact>> tests = TimeoutHarness.Extract(source).ToDictionary(t => t.Name[(t.Name.LastIndexOf('.') + 1)..], t => t.Extracted.Timeouts);

        Assert.Equal(["Timeout(5000)", "CancelAfter(9000)"], tests["Inherits"].Select(t => t.Text));
        Assert.Equal(5, tests["Inherits"][0].Span.Line);
        Assert.Equal(["CancelAfter(9000)", "Timeout(250)"], tests["Overrides"].Select(t => t.Text));
        Assert.Equal(["Timeout(5000)", "CancelAfter(9000)", "MaxTime(100)"], tests["AddsItsOwn"].Select(t => t.Text));
        Assert.Empty(tests["IgnoresAClassMaxTime"]);
    }

    [Fact]
    public void AnAttributeOfAnotherFrameworkIsNothing() =>
        Assert.Equal(["Timeout = 250"], TimeoutHarness.Single(TimeoutHarness.XUnit("await Task.Yield();", attribute: "Fact(Timeout = 250), Timeout(500)")).Select(t => t.Text));

    [Fact]
    public void ADelayIsARaceOnlyInsideWhenAny()
    {
        IReadOnlyList<TimeoutFact> facts = TimeoutHarness.Single(TimeoutHarness.XUnit(
            """
            await Task.Delay(100);
            var timeout = Task.Delay(250);
            await Task.WhenAny(work, timeout);
            await Task.WhenAny(work, Task.Delay(TimeSpan.FromSeconds(1), cts.Token));
            await Task.WhenAny(new Task[] { work, Task.Delay(Timeout.Infinite) });
            await Task.WhenAll(work, Task.Delay(500));
            var reused = Task.Delay(700);
            reused = Task.Delay(800);
            await Task.WhenAny(work, reused);
            """));

        Assert.All(facts, f => Assert.Equal("delayRace", f.Source));
        Assert.Equal(["Task.Delay(250)", "Task.Delay(TimeSpan.FromSeconds(1), cts.Token)", "Task.Delay(Timeout.Infinite)"], facts.Select(f => f.Text));
        Assert.Equal([Declared(250), Declared(1000), Infinite], facts.Select(f => f.Value));
    }

    [Fact]
    public void ADelaySharedByRacesIsOneFact()
    {
        IReadOnlyList<TimeoutFact> facts = TimeoutHarness.Single(TimeoutHarness.XUnit(
            """
            var timeout = Task.Delay(250);
            await Task.WhenAny(first, timeout);
            await Task.WhenAny(second, timeout, timeout);
            """));

        Assert.Equal(["Task.Delay(250)"], facts.Select(f => f.Text));
    }

    [Fact]
    public void SpansFollowTheirKind()
    {
        IReadOnlyList<TimeoutFact> facts = TimeoutHarness.Single(TimeoutHarness.XUnit(
            """
            using var cts = new CancellationTokenSource(250);
            await cts.Token.WaitHandle.WaitAsync(500).ConfigureAwait(false);
            Task.WaitAny(tasks, 1000);
            CancellationTokenSource typed = new(TimeSpan.FromSeconds(1));
            """,
            attribute: "Fact(Timeout = 5000)"));

        Assert.Equal(
            ["Timeout = 5000", "new CancellationTokenSource(250)", "WaitAsync(500)", "Task.WaitAny(tasks, 1000)", "new(TimeSpan.FromSeconds(1))"],
            facts.Select(f => f.Text));
    }

    [Fact]
    public void TheSameTextGivesTheSameFacts()
    {
        string source = File.ReadAllText(Xping.Testing.RepositoryPaths.Combine("samples", "timeouts", "values", "old.cs"));
        string first = TimeoutHarness.Json(TimeoutHarness.Extract(source)).ToJsonString();
        string second = TimeoutHarness.Json(TimeoutHarness.Extract(source)).ToJsonString();
        Assert.Equal(first, second);
    }

    private static TimeoutValue Declared(double ms) => new() { Kind = TimeoutValueKind.Declared, Ms = ms };

    // The value a CancellationTokenSource created with these arguments gets.
    private static TimeoutValue Cts(string arguments) =>
        TimeoutHarness.One(TimeoutHarness.XUnit($"using var cts = new CancellationTokenSource({arguments});")).Value;

    private static string NUnit(string attributes) => $$"""
        using NUnit.Framework;

        namespace Acme.Tests;

        public class SyncTests
        {
            [Test]
            {{attributes}}
            public void Syncs() => Syncer.Run();
        }
        """;

    private static string MSTest(string attributes) => $$"""
        using Microsoft.VisualStudio.TestTools.UnitTesting;

        namespace Acme.Tests;

        [TestClass]
        public class SyncTests
        {
            [TestMethod]
            {{attributes}}
            public void Syncs() => Syncer.Run();
        }
        """;
}
