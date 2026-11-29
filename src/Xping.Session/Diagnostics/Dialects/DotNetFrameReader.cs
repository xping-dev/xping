// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>Reads .NET stack traces.</summary>
internal sealed class DotNetFrameReader : FrameReader
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // "at Type.Method(args) in /file.cs:line 12". The runtime localizes "at", "in" and "line"
    // ("bei … in …:Zeile 12", "위치: … 파일 …:줄 12"), so the "at" word comes from a fixed list and
    // the rest is matched by shape: an identifier with a dot, a .NET argument list ("()" or
    // "Type name" pairs), then nothing or a location ending ":word number". The fixed word keeps
    // Python source lines ("return foo.bar()") out; the argument shape keeps JVM frames
    // ("(Foo.java:12)", "(Native Method)") out; the location keeps prose ("Expected Foo.Bar(x) to …")
    // out.
    private static readonly Regex FrameLine = new(
        @"^(?:at|bei|à|en|em|in|w|v|в|konum|場所|在|위치):?\s+" +
        @"(?<identifier>[^\s(]*\.[^\s(]+)" +
        @"(?<arguments>\((?!Native Method\)|Unknown Source\))(?:[^\s,()]+\s+[^\s,()]+(?:,\s*[^\s,()]+\s+[^\s,()]+)*)?\))" +
        @"(?:$|\s+\S+\s+.*:\S+\s+\d+$)",
        Options);

    /// <inheritdoc/>
    public override SignatureDialect Dialect => SignatureDialect.DotNet;

    /// <inheritdoc/>
    public override LineKind Read(string line, string? repositoryRoot, out ReadFrame frame)
    {
        Match match = FrameLine.Match(line);
        if (!match.Success)
        {
            frame = default;
            return LineKind.Other;
        }

        // Compiler-generated names carry ordinals ("<Place>d__5", "<>c__DisplayClass4_0") that
        // renumber when a method or lambda is added above, so they are rewritten to the method the
        // author declared. Generic arity stays: Repo`1 and Repo`2 are different types.
        string text = StackFrameLookup.DeclaredMethod(match.Groups["identifier"].Value) +
                      match.Groups["arguments"].Value;

        frame = new ReadFrame(text, FrameworkNamespaces.IsFramework(text));
        return LineKind.Frame;
    }
}
