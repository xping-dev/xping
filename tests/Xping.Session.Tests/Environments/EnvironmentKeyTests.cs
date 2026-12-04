// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Session.Models.Environments;

namespace Xping.Session.Tests.Environments;

// CA5394: the property test uses a seeded generator on purpose, so a failure replays; nothing secret.
#pragma warning disable CA5394
public sealed class EnvironmentKeyTests
{
    private static readonly RunnerClass LinuxX64 = new() { Os = RunnerOs.Linux, Arch = RunnerArch.X64 };

    [Fact]
    public void EveryPartHasItsSegmentInOrder() =>
        Assert.Equal(
            "windows-x64/image:win22/pool:Build Agents/job:CI:Test/leg:windows_net8",
            EnvironmentKey.Build(
                new RunnerClass { Os = RunnerOs.Windows, Arch = RunnerArch.X64, Image = "win22", Pool = "Build Agents" },
                new JobIdentity { Name = "CI:Test", MatrixLeg = "windows_net8" }));

    [Theory]
    [InlineData(null, null, "job:test", "job")]
    [InlineData(null, "pg16", "leg:pg16", "leg")]
    [InlineData("ubuntu24", null, "image:ubuntu24", "image")]
    public void AMissingPartShiftsNoOtherPart(string? image, string? leg, string expected, string part)
    {
        string? job = part == "job" ? "test" : null;

        Assert.Equal(
            expected,
            EnvironmentKey.Build(new RunnerClass { Image = image }, new JobIdentity { Name = job, MatrixLeg = leg }));
    }

    [Theory]
    [InlineData(RunnerOs.MacOS, null, "macos")]
    [InlineData(null, RunnerArch.Arm64, "arm64")]
    [InlineData(RunnerOs.Linux, RunnerArch.Arm, "linux-arm")]
    public void ThePlatformNamesWhatIsKnown(RunnerOs? os, RunnerArch? arch, string expected) =>
        Assert.Equal(expected, EnvironmentKey.Build(new RunnerClass { Os = os, Arch = arch }, null));

    [Fact]
    public void NoKnownPartIsDefault()
    {
        Assert.Equal(SessionEnvironment.DefaultKey, EnvironmentKey.Build(null, null));
        Assert.Equal(SessionEnvironment.DefaultKey, EnvironmentKey.Build(new RunnerClass { Image = " " }, new JobIdentity { Name = "  " }));
        Assert.Equal(
            SessionEnvironment.DefaultKey,
            EnvironmentKey.Build(new RunnerClass { Os = (RunnerOs)99, Arch = (RunnerArch)99 }, null));
    }

    [Fact]
    public void RunnerTagsStayOutOfTheKey() =>
        Assert.Equal(
            EnvironmentKey.Build(LinuxX64, new JobIdentity { Name = "test" }),
            EnvironmentKey.Build(LinuxX64 with { Tags = ["docker", "large"] }, new JobIdentity { Name = "test" }));

    [Fact]
    public void EscapedPartsAreUnambiguous()
    {
        // FU-001-0001: the interim key merged each of these pairs.
        Assert.NotEqual(Key(null, "a[b]", null), Key(null, "a", "b"));
        Assert.NotEqual(Key(null, "linux-x64/test", null), Key(LinuxX64, "test", null));
        Assert.NotEqual(Key(null, "x/leg:y", null), Key(null, "x", "y"));

        Assert.Equal("job:linux-x64%2Ftest", Key(null, "linux-x64/test", null));
        Assert.Equal("job:x%2Fleg:y", Key(null, "x/leg:y", null));
        Assert.Equal("job:100%25 cpu", Key(null, "100% cpu", null));
        Assert.Equal("job:a%09b%7Fc", Key(null, "a\tb\u007Fc", null));
        Assert.Equal("job:ci.yml:test/leg:2.7, mysql [é]", Key(null, "ci.yml:test", "2.7, mysql [é]"));
    }

    [Fact]
    public void EveryKeyMapsBackToOneSetOfParts()
    {
        // Deterministic: a fixed seed, so a failure always reproduces.
        var random = new Random(24);
        var seen = new Dictionary<string, Parts>(StringComparer.Ordinal);
        for (int i = 0; i < 5000; i++)
        {
            var parts = new Parts(
                Pick<RunnerOs?>(random, [null, RunnerOs.Linux, RunnerOs.Windows, RunnerOs.MacOS]),
                Pick<RunnerArch?>(random, [null, RunnerArch.X64, RunnerArch.X86, RunnerArch.Arm64, RunnerArch.Arm]),
                Value(random),
                Value(random),
                Value(random),
                Value(random));

            string key = EnvironmentKey.Build(
                new RunnerClass { Os = parts.Os, Arch = parts.Arch, Image = parts.Image, Pool = parts.Pool },
                new JobIdentity { Name = parts.Job, MatrixLeg = parts.Leg });

            Parts expected = parts.Normalized();
            Assert.Equal(expected, Parse(key));
            if (seen.TryGetValue(key, out Parts? earlier))
                Assert.Equal(earlier, expected);
            seen[key] = expected;
        }
    }

    [Fact]
    public void EnvSetsTheLegAndKeepsTheRunnerClassAndJob()
    {
        SessionEnvironment environment = Captured(LinuxX64 with { Image = "ubuntu24" }, new JobIdentity { Name = "ci.yml:test" });

        SessionEnvironment overridden = EnvironmentKey.WithOverride(environment, " windows-pg16 ");

        Assert.Equal("linux-x64/image:ubuntu24/job:ci.yml:test/leg:windows-pg16", overridden.Key);
        Assert.Equal(EnvironmentKeySource.Override, overridden.KeySource);
        Assert.Equal(new JobIdentity { Name = "ci.yml:test", MatrixLeg = "windows-pg16" }, overridden.Job);
        Assert.Same(environment.RunnerClass, overridden.RunnerClass);
        Assert.Same(environment.Runner, overridden.Runner);
    }

    [Fact]
    public void EnvReplacesAProviderLeg()
    {
        SessionEnvironment environment = Captured(LinuxX64, new JobIdentity { Name = "rspec", MatrixLeg = "2.7, mysql" });

        Assert.Equal("linux-x64/job:rspec/leg:nightly", EnvironmentKey.WithOverride(environment, "nightly").Key);
    }

    [Fact]
    public void ABlankOverrideBuildsTheKey()
    {
        SessionEnvironment environment = Captured(LinuxX64, new JobIdentity { Name = "test" });

        Assert.Same(environment, EnvironmentKey.WithOverride(environment, "  "));
        Assert.Same(environment, EnvironmentKey.WithOverride(environment, null));
        Assert.Equal("linux-x64/job:test", environment.Key);
    }

    [Fact]
    public void AnEnvValueIsEscaped()
    {
        SessionEnvironment environment = Captured(null, null);

        SessionEnvironment overridden = EnvironmentKey.WithOverride(environment, "net8/pg 100%");

        Assert.Equal("linux-x64/leg:net8%2Fpg 100%25", overridden.Key);
        Assert.Equal("net8/pg 100%", overridden.Job!.MatrixLeg);
    }

    [Fact]
    public void AnOverrideWinsOverBoth()
    {
        // A provider leg, and the job name: --env replaces the leg, keeps the job.
        SessionEnvironment provider = Captured(LinuxX64, new JobIdentity { Name = "test", MatrixLeg = "a" });
        SessionEnvironment other = Captured(LinuxX64, new JobIdentity { Name = "test", MatrixLeg = "b" });

        Assert.Equal(EnvironmentKey.WithOverride(provider, "pg16").Key, EnvironmentKey.WithOverride(other, "pg16").Key);
        Assert.NotEqual(provider.Key, other.Key);
    }

    [Theory]
    [InlineData("pg16", true)]
    [InlineData("  ", true)]
    [InlineData("a\u0001b", false)]
    [InlineData("a\u007Fb", false)]
    [InlineData("a\nb", false)]
    public void OnlyAValueWithoutControlCharactersIsAnOverride(string value, bool valid) =>
        Assert.Equal(valid, EnvironmentKey.OverrideProblem(value) is null);

    [Fact]
    public void AnOverrideIsAtMost256CodeUnits()
    {
        Assert.Null(EnvironmentKey.OverrideProblem(new string('a', 256)));
        Assert.Null(EnvironmentKey.OverrideProblem("  " + new string('a', 256) + "  "));
        Assert.NotNull(EnvironmentKey.OverrideProblem(new string('a', 257)));
        Assert.Throws<ArgumentException>(() => EnvironmentKey.WithOverride(Captured(null, null), new string('a', 257)));
    }

    private static string Key(RunnerClass? runnerClass, string? job, string? leg) =>
        EnvironmentKey.Build(runnerClass, new JobIdentity { Name = job, MatrixLeg = leg });

    private static SessionEnvironment Captured(RunnerClass? runnerClass, JobIdentity? job) =>
        EnvironmentCapture.Build(
            job,
            new RunnerFacts(runnerClass?.Os, runnerClass?.Arch, runnerClass?.Image, runnerClass?.Pool, null, null, "runner-1"),
            new HostFacts(RunnerOs.Linux, RunnerArch.X64, 4));

    private static T Pick<T>(Random random, T[] values) => values[random.Next(values.Length)];

    // Values made of what could confuse a parser: separators, labels, escapes, controls, spaces.
    private static string? Value(Random random)
    {
        string[] pieces = ["a", "Z", "/", "%", "%2F", ":", "-", " ", "\t", "\u0001", "\u007F", "job:", "leg:", "image:", "linux", "x64", "[b]", "é", "default"];
        if (random.Next(4) == 0)
            return null;

        var builder = new StringBuilder();
        int count = random.Next(1, 6);
        for (int i = 0; i < count; i++)
            builder.Append(Pick(random, pieces));
        return builder.ToString();
    }

    // Test-only: readers never split a key (Spec 024 §6). This proves one could.
    private static Parts Parse(string key)
    {
        var parts = new Parts(null, null, null, null, null, null);
        if (key == SessionEnvironment.DefaultKey)
            return parts;

        string[] segments = key.Split('/');
        int start = 0;
        if (!segments[0].Contains(':', StringComparison.Ordinal))
        {
            foreach (string name in segments[0].Split('-'))
            {
                parts = name switch
                {
                    "linux" => parts with { Os = RunnerOs.Linux },
                    "windows" => parts with { Os = RunnerOs.Windows },
                    "macos" => parts with { Os = RunnerOs.MacOS },
                    "x64" => parts with { Arch = RunnerArch.X64 },
                    "x86" => parts with { Arch = RunnerArch.X86 },
                    "arm64" => parts with { Arch = RunnerArch.Arm64 },
                    "arm" => parts with { Arch = RunnerArch.Arm },
                    _ => throw new FormatException($"Unknown platform '{name}' in '{key}'."),
                };
            }

            start = 1;
        }

        foreach (string segment in segments.Skip(start))
        {
            int colon = segment.IndexOf(':', StringComparison.Ordinal);
            string value = Unescape(segment[(colon + 1)..]);
            parts = segment[..colon] switch
            {
                "image" => parts with { Image = value },
                "pool" => parts with { Pool = value },
                "job" => parts with { Job = value },
                "leg" => parts with { Leg = value },
                _ => throw new FormatException($"Unknown segment '{segment}' in '{key}'."),
            };
        }

        return parts;
    }

    private static string Unescape(string value)
    {
        var builder = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '%')
            {
                builder.Append((char)int.Parse(value.AsSpan(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                i += 2;
            }
            else
            {
                builder.Append(value[i]);
            }
        }

        return builder.ToString();
    }

    private sealed record Parts(RunnerOs? Os, RunnerArch? Arch, string? Image, string? Pool, string? Job, string? Leg)
    {
        public Parts Normalized() => this with { Image = Trim(Image), Pool = Trim(Pool), Job = Trim(Job), Leg = Trim(Leg) };

        private static string? Trim(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
