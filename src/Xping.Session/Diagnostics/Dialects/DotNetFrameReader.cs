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
    // ("bei … in …:Zeile 12", "於 … 於 …: 行 12"), so the "at" word comes from a fixed list and the
    // rest is matched by shape: an identifier with a dot, a .NET argument list, then nothing or a
    // location ending ":word number". The fixed word keeps Python source lines ("return foo.bar()")
    // out; the argument shape keeps JVM frames out; the location keeps prose
    // ("Expected Foo.Bar(x) to …") out.
    //
    // An argument is a type, optionally followed by a name: stubs print "(Object, Object, IntPtr*)".
    // .NET prints a parameter's short type name, so a type never holds "." or ":", which is what
    // keeps "(Foo.java:12)" and "(Foo.java)" out; "(Native Method)" and "(Unknown Source)" are
    // excluded by name. Array ranks ("Int32[,]") may hold commas.
    private const string ArgumentType = @"[^\s,()\[\].:]+(?:\[[^\]]*\])*";
    private const string Argument = ArgumentType + @"(?:\s+[^\s,()]+)?";

    private static readonly Regex FrameLine = new(
        @"^(?:at|bei|à|en|em|in|w|v|в|konum|場所|在|於|위치):?\s+" +
        @"(?<identifier>[^\s(]*\.[^\s(]+)" +
        @"(?<arguments>\((?!Native Method\)|Unknown Source\))(?:" + Argument + @"(?:,\s*" + Argument + @")*)?\))" +
        @"(?:$|\s+\S+\s+.*:\s*\S+\s+\d+$)",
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
