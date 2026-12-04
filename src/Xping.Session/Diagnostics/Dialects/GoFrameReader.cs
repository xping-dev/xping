// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>Reads <c>go test</c> output: a panic's goroutine trace and the test's log lines.</summary>
/// <remarks>
/// Go writes a panic frame as two lines, the function and then its file. Only the function line is
/// read, so the frame names the function, like the JVM and .NET dialects.
/// </remarks>
internal sealed class GoFrameReader : FrameReader
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // example.com/shop/cart.(*Cart).Total(...) or example.com/shop.TestTotal(0x40000036c0?).
    private static readonly Regex FunctionLine = new(
        @"^(?<function>[\w.~/-]*(?:\(\*?[\w.\[\]]+\))?[\w.\[\]]*)\((?<args>[^()]*)\)$",
        Options);

    // Go prints arguments as hex words, "?" after one it is unsure of, braces around a struct's or
    // slice's words, and "..." for an inlined call or past the tenth word. Anything else in the
    // parentheses is not a Go frame: "cart.total(order)" or a Python dict in a source line must
    // not read as one.
    private const string Word = @"0x[0-9a-f]+\??|\.\.\.";
    private const string Group = @"\{(?:" + Word + @")(?:, (?:" + Word + @"))*\}";
    private const string Argument = Word + "|" + Group;

    private static readonly Regex Arguments = new(@"^(?:" + Argument + @")(?:, (?:" + Argument + @"))*$", Options);

    // t.Errorf and t.Log: "    cart_test.go:22: Total() = 41, want 42". Go writes the file name only.
    private static readonly Regex LogLine = new(@"^(?<file>[\w.-]+\.go):\d+:(?:\s|$)", Options);

    // "TestTotal.func1", "func1.2", "gowrap1": closures and wrappers, numbered in declaration order.
    private static readonly Regex ClosureOrdinal = new(@"\.(?:func|gowrap|deferwrap)\d+(?:\.\d+)*", Options);

    private static readonly string[] Roots =
    [
        "runtime.", "testing.", "reflect.",
        "github.com/stretchr/testify/", "gotest.tools/",
        "github.com/onsi/ginkgo", "github.com/onsi/gomega",
    ];

    /// <inheritdoc/>
    public override SignatureDialect Dialect => SignatureDialect.Go;

    /// <inheritdoc/>
    public override LineKind Read(string line, string? repositoryRoot, out ReadFrame frame)
    {
        frame = default;

        Match log = LogLine.Match(line);
        if (log.Success)
        {
            frame = new ReadFrame(log.Groups["file"].Value, IsFramework: false);
            return LineKind.Frame;
        }

        Match match = FunctionLine.Match(line);
        if (!match.Success)
            return LineKind.Other;

        string function = match.Groups["function"].Value;
        string args = match.Groups["args"].Value;

        // The builtin panic is the only function without a package. "main.main()" and other calls
        // without arguments are read only when they carry an import path: on their own they look
        // like any method call in a message.
        bool known = function == "panic"
            || (function.IndexOf('.') > 0 && (Arguments.IsMatch(args) || (args.Length == 0 && function.IndexOf('/') > 0)));
        if (!known)
            return LineKind.Other;

        function = ClosureOrdinal.Replace(function, string.Empty);
        frame = new ReadFrame(function, IsFramework(function));
        return LineKind.Frame;
    }

    private static bool IsFramework(string function)
    {
        if (function == "panic")
            return true;

        foreach (string root in Roots)
        {
            if (function.StartsWith(root, System.StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
