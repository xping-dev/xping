// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Xping.Core.Rules.Inputs;
using Xping.History.Model;
using Xping.History.Tests.Fold;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Tests.Size;

/// <summary>
/// The generated suite: realistic FQN keys, a fixed base duration per test, 2% flaky tests and 1%
/// that fail now and then. Every run jitters each duration, as real runs do, so git can't share them.
/// </summary>
internal sealed class TestPopulation
{
    private static readonly string[] Areas = ["Checkout", "Catalog", "Orders", "Payments", "Shipping", "Accounts", "Search", "Pricing"];
    private static readonly string[] Verbs = ["Returns", "Refuses", "Creates", "Updates", "Removes", "Validates", "Calculates", "Sends"];
    private static readonly string[] Nouns = ["ExpiredCard", "EmptyCart", "Discount", "Address", "Invoice", "Refund", "Token", "Total"];

    private readonly Seeded _random;
    private readonly double[] _baseMs;
    private readonly Kind[] _kinds;

    public TestPopulation(int tests, ulong seed)
    {
        _random = new Seeded(seed);
        Keys = new string[tests];
        _baseMs = new double[tests];
        _kinds = new Kind[tests];
        for (int i = 0; i < tests; i++)
        {
            string area = Areas[i % Areas.Length];
            int cls = i / 20;
            Keys[i] = string.Create(
                CultureInfo.InvariantCulture,
                $"fqn:Acme.Shop.{area}.Tests.{area}ServiceTests{cls:D3}.{Verbs[_random.Next(Verbs.Length)]}{Nouns[_random.Next(Nouns.Length)]}{i % 20:D2}");

            // Log-uniform from 1 ms to about 3 s: most tests are fast, a few are slow.
            _baseMs[i] = Math.Exp(NextDouble() * 8);
            int kind = _random.Next(100);
            _kinds[i] = kind < 2 ? Kind.Flaky : kind < 3 ? Kind.Failing : Kind.Stable;
        }
    }

    private enum Kind
    {
        Stable,
        Flaky,
        Failing,
    }

    public string[] Keys { get; }

    public static SessionEnvironment Environment(int index) => new()
    {
        Key = string.Create(CultureInfo.InvariantCulture, $"linux-x64/ubuntu24/test-net{8 + index}"),
        KeySource = EnvironmentKeySource.Auto,
        RunnerClass = new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64, Image = "ubuntu24" },
        Job = new JobIdentity { Name = "test", MatrixLeg = string.Create(CultureInfo.InvariantCulture, $"net{8 + index}") },
        Runner = new RunnerInfo { Type = RunnerType.Hosted, CpuCount = 4 },
    };

    public RunFile Run(int number, DateTimeOffset startedAt, SessionEnvironment environment)
    {
        var tests = new RunTest[Keys.Length];
        for (int i = 0; i < Keys.Length; i++)
            tests[i] = Test(i);

        string id = number.ToString(CultureInfo.InvariantCulture);
        return new RunFile
        {
            Producer = HistoryModels.Producer,
            Run = new RunInfo
            {
                Provider = CiProvider.GitHub,
                Repository = "acme/shop",
                RunId = string.Create(CultureInfo.InvariantCulture, $"{19_000_000_000L + number}"),
                RunAttempt = 1,
                JobAttempt = "1",
                CommitSha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(id)), 0, 20),
                Branch = "main",
                StartedAt = startedAt,
                RecordedAt = startedAt.AddMinutes(9),
            },
            Environment = environment,
            Tests = tests,
        };
    }

    private RunTest Test(int index)
    {
        double ms = ExpRound(_baseMs[index] * (0.85 + (0.3 * NextDouble())));
        Kind kind = _kinds[index];
        if (kind == Kind.Flaky && _random.Next(100) < 5)
        {
            return new RunTest
            {
                Key = Keys[index],
                Outcome = RunOutcome.Flaky,
                DurationMs = ms,
                Attempts =
                [
                    new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail, DurationMs = ms, Signature = Signature(index) },
                    new RunAttempt { Number = 2, Origin = AttemptOrigin.FrameworkRetry, Outcome = AttemptOutcome.Pass, DurationMs = ms },
                ],
            };
        }

        if (kind == Kind.Failing && _random.Next(100) < 2)
        {
            return new RunTest
            {
                Key = Keys[index],
                Outcome = RunOutcome.Fail,
                Attempts = [new RunAttempt { Number = 1, Origin = AttemptOrigin.Initial, Outcome = AttemptOutcome.Fail, DurationMs = ms, Signature = Signature(index) }],
            };
        }

        return new RunTest { Key = Keys[index], Outcome = RunOutcome.Pass, DurationMs = ms };
    }

    private static FailureSignature Signature(int index) => new()
    {
        Version = 1,
        Hash = string.Create(CultureInfo.InvariantCulture, $"{0x9c1e8d4a00000000UL + (ulong)index:x16}"),
        Dialect = SignatureDialect.DotNet,
        Quality = SignatureQuality.Full,
        ExceptionType = "Xunit.Sdk.EqualException",
        Site = FailureSite.TestBody,
    };

    // EXPERIMENT
    public static readonly AsyncLocal<string> Mode = new();

    private static double ExpRound(double v)
    {
        string mode = Mode.Value ?? "2dp";
        if (mode == "2dp") return Math.Round(v, 2, MidpointRounding.AwayFromZero);
        if (mode == "1ms") return Math.Round(v, 0, MidpointRounding.AwayFromZero);
        int sig = mode == "3sig" ? 3 : 2;
        int digits = sig - 1 - (int)Math.Floor(Math.Log10(v));
        digits = Math.Min(digits, 2);
        return digits >= 0 ? Math.Round(v, digits, MidpointRounding.AwayFromZero) : Math.Round(v / Math.Pow(10, -digits), MidpointRounding.AwayFromZero) * Math.Pow(10, -digits);
    }

    private double NextDouble() => _random.Next(1_000_000) / 1_000_000.0;
}
