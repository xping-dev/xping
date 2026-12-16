// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using static Xping.Core.Tests.Rerun.Reruns;

namespace Xping.Core.Tests.Rerun;

public sealed class CommandLinesTests
{
    [Theory]
    [InlineData("a", 1)]
    [InlineData("", 2)]
    [InlineData("a b", 5)] // "a b"
    [InlineData(@"a\b", 3)]
    [InlineData(@"a b\", 7)] // "a b\\"
    [InlineData("a\"b", 6)] // "a\"b"
    [InlineData("a\\\"b", 8)] // "a\\\"b"
    [InlineData(@"a \b", 6)] // "a \b"
    public void LengthsAreThoseWindowsQuotingGives(string argument, int expected)
    {
        Assert.Equal(expected, CommandLines.Length([argument]));
        Assert.Equal(expected + 2, CommandLines.Length(["x", argument]));
    }

    [Theory]
    [InlineData('%')]
    [InlineData('^')]
    [InlineData('&')]
    [InlineData('|')]
    [InlineData('<')]
    [InlineData('>')]
    [InlineData('(')]
    [InlineData(')')]
    [InlineData('"')]
    [InlineData('!')]
    public void CmdMetacharactersMakeAnInvocationUnsafe(char c)
    {
        Assert.False(Only(Template("run {name}", Test(displayName: "x " + c + " calc"))).CmdSafe);
        Assert.True(Only(Template("run {name}", Test(displayName: "x calc"))).CmdSafe);
    }

    [Theory]
    [InlineData('\n')]
    [InlineData('\r')]
    [InlineData('\t')]
    [InlineData('\u001f')]
    public void ControlCharactersMakeAnInvocationUnsafe(char c) =>
        Assert.False(Only(Template("run {name}", Test(displayName: "x" + c + "calc"))).CmdSafe);
}
