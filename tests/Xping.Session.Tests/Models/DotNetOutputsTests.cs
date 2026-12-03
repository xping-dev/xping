// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Session.Tests.Models;

/// <summary>Assembly and target from a test binary's path (Spec 020 §5.3, Spec 061 §6).</summary>
public sealed class DotNetOutputsTests
{
    [Theory]
    [InlineData("/home/runner/work/acme/acme/tests/Acme.Shop.Tests/bin/Debug/net10.0/Acme.Shop.Tests.dll", "Acme.Shop.Tests", "net10.0")]
    [InlineData(@"D:\a\acme\acme\tests\Acme.Shop.Tests\bin\Release\net8.0\Acme.Shop.Tests.exe", "Acme.Shop.Tests", "net8.0")]
    [InlineData("/r/bin/Release/net8.0/win-x64/Acme.Shop.Tests.dll", "Acme.Shop.Tests", "net8.0")]
    [InlineData("/r/bin/Release/net8.0/linux-musl-x64/Acme.Shop.Tests.dll", "Acme.Shop.Tests", "net8.0")]
    [InlineData("/r/bin/Release/net8.0-windows/Acme.Shop.Tests.dll", "Acme.Shop.Tests", "net8.0-windows")]
    [InlineData("/r/bin/Release/net8.0-windows10.0.19041.0/win-arm64/Acme.Shop.Tests.dll", "Acme.Shop.Tests", "net8.0-windows10.0.19041.0")]
    [InlineData("/r/bin/Debug/netcoreapp3.1/A.dll", "A", "netcoreapp3.1")]
    [InlineData("/r/bin/Debug/net48/A.dll", "A", "net48")]
    [InlineData("/r/bin/Debug/netstandard2.0/A.dll", "A", "netstandard2.0")]
    [InlineData("/r/bin/Debug/A.dll", "A", null)]
    [InlineData("/r/bin/Debug/win-x64/A.dll", "A", null)]
    [InlineData("Acme.Shop.Tests.dll", "Acme.Shop.Tests", null)]
    public void TheAssemblyAndTargetComeFromADllPath(string path, string assembly, string? target) =>
        Assert.Equal(new DotNetOutput(assembly, target), DotNetOutputs.Parse(path));

    [Theory]
    [InlineData("/r/artifacts/bin/Acme.Shop.Tests/debug_net8.0/Acme.Shop.Tests.dll", "net8.0")]
    [InlineData("/r/artifacts/bin/Acme.Shop.Tests/release_net8.0_win-x64/Acme.Shop.Tests.dll", "net8.0")]
    [InlineData(@"C:\r\artifacts\bin\Acme.Shop.Tests\release_net10.0\Acme.Shop.Tests.dll", "net10.0")]
    [InlineData("/r/artifacts/bin/Acme.Shop.Tests/debug/Acme.Shop.Tests.dll", null)]
    [InlineData("/r/artifacts/bin/Acme.Shop.Tests/release_win-x64/Acme.Shop.Tests.dll", null)]
    public void TheArtifactsLayoutNamesTheTarget(string path, string? target) =>
        Assert.Equal(target, DotNetOutputs.Parse(path).Target);

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("///")]
    public void NoPathGivesNothing(string? path) =>
        Assert.Equal(new DotNetOutput(null, null), DotNetOutputs.Parse(path));
}
