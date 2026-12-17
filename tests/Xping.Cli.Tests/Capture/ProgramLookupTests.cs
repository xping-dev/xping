// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Capture;
using Xping.Core;

namespace Xping.Cli.Tests.Capture;

public sealed class ProgramLookupTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), "xping-lookup-" + Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string Place(string directory, string file)
    {
        string full = Path.Combine(_root, directory, file);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "");
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(full, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return full;
    }

    private string PathOf(params string[] directories) =>
        string.Join(Path.PathSeparator, directories.Select(d => Path.Combine(_root, d)));

    [Fact]
    public void PathExtIsTriedOnWindows()
    {
        // Named as PATHEXT spells it: Windows' file system ignores case, Linux's doesn't.
        string cmd = Place("bin", "runner.CMD");

        ProgramLookupResult found = ProgramLookup.Find("runner", Path.Combine(_root, "work"), PathOf("bin"), ".EXE;.CMD", windows: true);

        Assert.Equal(cmd, found.Path, ignoreCase: true);
        Assert.True(ProgramLookup.IsBatchFile(found.Path!));
    }

    [Fact]
    public void ANameWithAnExtensionIsFoundAsGiven()
    {
        string cmd = Place("bin", "runner.cmd");
        _ = Place("bin", "runner.cmd.exe");

        ProgramLookupResult found = ProgramLookup.Find("runner.cmd", Path.Combine(_root, "work"), PathOf("bin"), ".EXE;.CMD", windows: true);

        Assert.Equal(cmd, found.Path, ignoreCase: true);
    }

    [Fact]
    public void TheWorkingDirectoryIsSearchedFirstOnWindows()
    {
        string local = Place("work", "runner.EXE");
        _ = Place("bin", "runner.EXE");

        Assert.Equal(local, ProgramLookup.Find("runner", Path.Combine(_root, "work"), PathOf("bin"), null, windows: true).Path, ignoreCase: true);
    }

    [Fact]
    public void TheWorkingDirectoryIsNotSearchedOnUnix()
    {
        _ = Place("work", "runner");

        ProgramLookupResult result = ProgramLookup.Find("runner", Path.Combine(_root, "work"), PathOf("bin"), null, windows: false);

        Assert.Equal(ExitCodes.CommandNotFound, result.ExitCode);
        Assert.Equal("runner: not found on PATH", result.Message);
    }

    [Fact]
    public void AMissingRelativePathIs127() =>
        Assert.Equal(ExitCodes.CommandNotFound, ProgramLookup.Find("./nope", _root, null, null, windows: false).ExitCode);

    [Fact]
    public void ADirectoryIs126()
    {
        _ = Directory.CreateDirectory(Path.Combine(_root, "bin", "runner"));

        Assert.Equal(ExitCodes.CommandNotExecutable, ProgramLookup.Find("./bin/runner", _root, null, null, windows: false).ExitCode);
    }

    // Skipped on Windows at run time; the attribute tells the platform analyzer.
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void AFileWithoutTheExecuteBitIs126()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Unix only.");
        string plain = Place("bin", "runner");
        File.SetUnixFileMode(plain, UnixFileMode.UserRead | UnixFileMode.UserWrite);

        ProgramLookupResult onPath = ProgramLookup.Find("runner", _root, PathOf("bin"), null, windows: false);
        ProgramLookupResult named = ProgramLookup.Find("bin/runner", _root, null, null, windows: false);

        Assert.Equal(ExitCodes.CommandNotExecutable, onPath.ExitCode);
        Assert.Equal(ExitCodes.CommandNotExecutable, named.ExitCode);
        Assert.Contains("is not executable", onPath.Message, StringComparison.Ordinal);
    }

    // Skipped on Windows at run time; the attribute tells the platform analyzer.
    [Fact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void AnExecutableLaterOnPathWinsOverOneThatIsNot()
    {
        if (OperatingSystem.IsWindows())
            Assert.Skip("Unix only.");
        File.SetUnixFileMode(Place("a", "runner"), UnixFileMode.UserRead);
        string usable = Place("b", "runner");

        Assert.Equal(usable, ProgramLookup.Find("runner", _root, PathOf("a", "b"), null, windows: false).Path);
    }
}
