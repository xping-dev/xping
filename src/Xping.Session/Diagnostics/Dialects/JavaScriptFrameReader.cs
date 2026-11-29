// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Text.RegularExpressions;
using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>Reads Node/V8 stack traces: jest, mocha, vitest.</summary>
internal sealed class JavaScriptFrameReader : FrameReader
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    private const string Anonymous = "<anonymous>";

    // "at fn (/src/x.js:1:2)", "at async fn (…)", "at new Foo (…)", "at /src/x.js:1:2". A location
    // without line and column ("(<anonymous>)", "(index 0)") is not a frame worth reading.
    private static readonly Regex FrameLine = new(
        @"^at\s+(?:async\s+)?(?:new\s+)?" +
        @"(?:(?<function>[^\s(]+(?:\s+\[as\s+[^\]]+\])?)\s+\((?<path>.+):\d+:\d+\)|(?<bare>[^\s()]+):\d+:\d+)$",
        Options);

    // vitest prints its own frames: " ❯ fn src/cart.ts:5:9", " ❯ src/cart.test.ts:12:26".
    private static readonly Regex VitestLine = new(
        @"^❯\s+(?:(?<function>\S+)\s+)?(?<bare>[^\s()]+):\d+:\d+$",
        Options);

    // "fn [as alias]": the alias depends on how the function was reached.
    private static readonly Regex Alias = new(@"\s+\[as\s+[^\]]+\]$", Options);

    /// <inheritdoc/>
    public override SignatureDialect Dialect => SignatureDialect.JavaScript;

    /// <inheritdoc/>
    public override LineKind Read(string line, string? repositoryRoot, out ReadFrame frame)
    {
        Match match = FrameLine.Match(line);
        if (!match.Success)
            match = VitestLine.Match(line);

        if (!match.Success)
        {
            frame = default;
            return LineKind.Other;
        }

        string function = match.Groups["function"].Success
            ? Alias.Replace(match.Groups["function"].Value, string.Empty)
            : Anonymous;
        if (function == "Object.<anonymous>")
            function = Anonymous;

        string raw = match.Groups["bare"].Success ? match.Groups["bare"].Value : match.Groups["path"].Value;

        string slashed = FramePaths.Slashed(raw);
        string path = FramePaths.Normalize(slashed, repositoryRoot);

        frame = new ReadFrame(path + ":" + function, IsFramework(slashed));
        return LineKind.Frame;
    }

    private static bool IsFramework(string slashed) =>
        slashed.StartsWith("node:", StringComparison.Ordinal) ||
        slashed.StartsWith("internal/", StringComparison.Ordinal) ||
        FramePaths.HasSegment(slashed, "node_modules/");
}
