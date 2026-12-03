// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Environments;

namespace Xping.Session.Tests.Models;

public sealed class EnvironmentKeyTests
{
    [Fact]
    public void EveryPartIsUsed() =>
        Assert.Equal(
            "linux-x64/test[net8.0]",
            EnvironmentKey.Build(
                new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
                new JobIdentity { Name = "test", MatrixLeg = "net8.0" }));

    [Theory]
    [InlineData(RunnerOs.MacOS, null, null, null, "macos")]
    [InlineData(null, RunnerArch.Arm64, null, null, "arm64")]
    [InlineData(null, null, "test", null, "test")]
    [InlineData(null, null, null, "3", "[3]")]
    [InlineData(RunnerOs.Windows, null, "build", null, "windows/build")]
    public void AnAbsentPartIsLeftOut(RunnerOs? os, RunnerArch? arch, string? job, string? leg, string expected) =>
        Assert.Equal(
            expected,
            EnvironmentKey.Build(new RunnerClass { Os = os, Arch = arch }, new JobIdentity { Name = job, MatrixLeg = leg }));

    [Fact]
    public void NoKnownPartGivesTheDefaultKey()
    {
        Assert.Equal(SessionEnvironment.DefaultKey, EnvironmentKey.Build(null, null));
        Assert.Equal(SessionEnvironment.DefaultKey, EnvironmentKey.Build(new RunnerClass(), new JobIdentity { Name = "  " }));
    }

    [Fact]
    public void AnOverrideKeyIsNotRebuilt()
    {
        var environment = new SessionEnvironment
        {
            Key = "nightly",
            KeySource = EnvironmentKeySource.Override,
            Job = new JobIdentity { Name = "test" },
        };

        Assert.Same(environment, EnvironmentKey.Rebuild(environment));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void ABlankOverrideIsBuiltInstead(string key)
    {
        SessionEnvironment rebuilt = EnvironmentKey.Rebuild(new SessionEnvironment
        {
            Key = key,
            KeySource = EnvironmentKeySource.Override,
            Job = new JobIdentity { Name = "test" },
        });

        Assert.Equal("test", rebuilt.Key);
        Assert.Equal(EnvironmentKeySource.Auto, rebuilt.KeySource);
    }

    [Fact]
    public void AnUnknownOsOrArchitectureIsLeftOut() =>
        Assert.Equal(
            "test",
            EnvironmentKey.Build(new RunnerClass { Os = (RunnerOs)99, Arch = (RunnerArch)99 }, new JobIdentity { Name = "test" }));

    [Fact]
    public void AnAutoKeyIsRebuiltFromItsParts() =>
        Assert.Equal(
            "test",
            EnvironmentKey.Rebuild(new SessionEnvironment
            {
                Key = "stale",
                KeySource = EnvironmentKeySource.Auto,
                Job = new JobIdentity { Name = "test" },
            }).Key);

    [Fact]
    public void AnEnvOverrideSetsOnlyTheLegAndTheKey()
    {
        var environment = new SessionEnvironment
        {
            Key = "linux-x64/test[net8.0]",
            KeySource = EnvironmentKeySource.Auto,
            RunnerClass = new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64, Image = "ubuntu24" },
            Job = new JobIdentity { Name = "test", MatrixLeg = "net8.0" },
        };

        SessionEnvironment overridden = EnvironmentKey.WithOverride(environment, " pg16 ");

        Assert.Equal(new JobIdentity { Name = "test", MatrixLeg = "pg16" }, overridden.Job);
        Assert.Equal("linux-x64/test[pg16]", overridden.Key);
        Assert.Equal(EnvironmentKeySource.Override, overridden.KeySource);
        Assert.Same(environment.RunnerClass, overridden.RunnerClass);
        Assert.Same(environment, EnvironmentKey.WithOverride(environment, "  "));
        Assert.Same(environment, EnvironmentKey.WithOverride(environment, null));
    }
}
