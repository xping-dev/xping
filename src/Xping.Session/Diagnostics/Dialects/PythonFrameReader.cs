// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>Reads Python tracebacks and pytest's own trace formats.</summary>
internal sealed class PythonFrameReader : FrameReader
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // Traceback: File "/src/app/orders.py", line 12, in place
    private static readonly Regex TracebackLine = new(
        @"^File ""(?<path>[^""]+)"", line \d+, in (?<function>\S+)$",
        Options);

    // pytest, long and --tb=short: tests/test_orders.py:12: in test_place
    private static readonly Regex PytestLine = new(
        @"^(?<path>\S+\.py):\d+: in (?<function>\S+)$",
        Options);

    // pytest's default (long) format names no function. Its closing line names the exception
    // (tests/test_orders.py:12: AssertionError) and the lines above it nothing (shop/orders.py:9:).
    private static readonly Regex PytestLongLine = new(
        @"^(?<path>\S+\.py):\d+:(?: (?<type>[A-Za-z_][\w.]*))?$",
        Options);

    private static readonly string[] FrameworkSegments =
    [
        "site-packages/", "dist-packages/", "_pytest/", "pluggy/", "unittest/",
    ];

    // The standard library sits in a version-named directory: /usr/lib/python3.12/ on Unix;
    // C:/Python312/Lib/, …/Programs/Python/Python312/Lib/ or the runner's
    // hostedtoolcache/windows/Python/3.12.0/x64/Lib/ on Windows. The Windows forms need the
    // version next to "Python", so a repository's own "python-sdk/…/lib/" is not taken for it.
    private static readonly Regex StandardLibrary = new(
        @"(?:^|/)lib/python3[^/]*/|(?:^|/)(?:python3\d*|python/3[\d.]*/(?:x64|x86|arm64))/lib/",
        Options | RegexOptions.IgnoreCase);

    /// <inheritdoc/>
    public override SignatureDialect Dialect => SignatureDialect.Python;

    /// <inheritdoc/>
    public override LineKind Read(string line, string? repositoryRoot, out ReadFrame frame)
    {
        Match match = TracebackLine.Match(line);
        if (!match.Success)
            match = PytestLine.Match(line);

        string? function = null;
        if (match.Success)
        {
            function = match.Groups["function"].Value;
        }
        else
        {
            match = PytestLongLine.Match(line);
            if (!match.Success)
            {
                frame = default;
                return LineKind.Other;
            }
        }

        string raw = match.Groups["path"].Value;
        string slashed = FramePaths.Slashed(raw);
        string path = FramePaths.Normalize(slashed, repositoryRoot);

        frame = new ReadFrame(function is null ? path : path + ":" + function, IsFramework(raw, slashed));
        return LineKind.Frame;
    }

    // Judged on the full path, before normalization keeps only its tail: "lib/python3.12/" would
    // not survive the cut.
    private static bool IsFramework(string raw, string slashed)
    {
        if (raw.StartsWith("<frozen", System.StringComparison.Ordinal))
            return true;

        if (StandardLibrary.IsMatch(slashed))
            return true;

        foreach (string segment in FrameworkSegments)
        {
            if (FramePaths.HasSegment(slashed, segment))
                return true;
        }

        return false;
    }
}
