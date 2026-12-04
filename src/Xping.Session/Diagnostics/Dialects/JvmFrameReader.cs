// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Text.RegularExpressions;
using Xping.Session.Models.Executions;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>Reads JVM stack traces: Java, Kotlin, Scala.</summary>
internal sealed class JvmFrameReader : FrameReader
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.Compiled;

    // "at com.acme.Foo.bar(Foo.java:12)", "(Native Method)", "(Unknown Source)", "(Foo.kt)": the
    // location is a file with an extension, so ".Bar(Object)" stays a .NET frame. No
    // space before "(": that is what tells it from a Node frame. Spaces inside are allowed, for
    // Kotlin's backticked test names ("CartTest.checkout fails on empty cart").
    private static readonly Regex FrameLine = new(
        @"^at\s+(?<method>[^\s()][^()]*\.[^()]*[^\s()])\((?:Native Method|Unknown Source|[^\s():]+\.[A-Za-z]+(?::\d+)?)\)(?:\s+~?\[[^\]]*\])?$",
        Options);

    // "java.base/", "java.base@17.0.2/", "app//": the class loader or module, which differs between
    // a Gradle and a Maven run of the same test.
    private static readonly Regex ModulePrefix = new(@"^[\w.@-]*//?(?=[^/]*\.)", Options);

    // "Foo$$Lambda$14/0x0000000800c03000", "Foo$$Lambda/0x…" and Java 8's "Foo$$Lambda$1/1283928880":
    // a JVM-generated lambda class whose number and suffix change between runs.
    private static readonly Regex LambdaClass = new(@"\$\$Lambda(?:\$\d+)?(?:/(?:0x[0-9a-fA-F]+|\d+))?", Options);

    // "lambda$add$0" is the body of a lambda declared in "add"; the ordinal renumbers when another
    // lambda is added above.
    private static readonly Regex LambdaMethod = new(@"lambda\$(?<name>[^$.]+)\$\d+", Options);

    // Kotlin 2 names a lambda's body after the function it is declared in: "add$lambda$0", and
    // "add$lambda$0$0" for one nested in an inlined lambda. Rewritten before "lambda$…$N" above,
    // which would otherwise take the first ordinal for the name.
    private static readonly Regex KotlinLambdaMethod = new(@"\$lambda(?:\$\d+)+$", Options);

    // "Foo$1": an anonymous class, numbered in declaration order.
    private static readonly Regex AnonymousOrdinal = new(@"\$\d+(?=[.$]|$)", Options);

    private static readonly string[] Roots =
    [
        "java.", "javax.", "jdk.", "sun.", "com.sun.",
        "kotlin.", "kotlinx.", "scala.",
        "org.junit.", "junit.", "org.opentest4j.",
        "org.assertj.", "org.hamcrest.",
        "org.mockito.", "io.mockk.",
        "org.testng.", "io.kotest.", "org.spockframework.",
        "org.gradle.", "org.apache.maven.surefire.",
        "worker.org.gradle.",
    ];

    /// <inheritdoc/>
    public override SignatureDialect Dialect => SignatureDialect.Jvm;

    /// <inheritdoc/>
    public override LineKind Read(string line, string? repositoryRoot, out ReadFrame frame)
    {
        frame = default;

        // Only the outermost exception is signed: a cause chain repeats frames, and how much of it
        // the runner prints varies.
        if (line.StartsWith("Caused by:", StringComparison.Ordinal))
            return LineKind.End;

        Match match = FrameLine.Match(line);
        if (!match.Success)
            return LineKind.Other;

        string method = ModulePrefix.Replace(match.Groups["method"].Value, string.Empty);
        // "$$" is a literal "$" in a replacement pattern.
        method = LambdaClass.Replace(method, "$$$$Lambda");
        method = KotlinLambdaMethod.Replace(method, string.Empty);
        method = LambdaMethod.Replace(method, "${name}");
        method = AnonymousOrdinal.Replace(method, string.Empty);

        frame = new ReadFrame(method, IsFramework(method));
        return LineKind.Frame;
    }

    private static bool IsFramework(string method)
    {
        foreach (string root in Roots)
        {
            if (method.StartsWith(root, StringComparison.Ordinal))
                return true;
        }

        return false;
    }
}
