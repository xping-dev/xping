// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using Xping.Core.Diagnostics;
using Xping.Evidence.Results;
using Xping.Session.Identity;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.JUnit;

/// <summary>
/// The JUnit format itself (Spec 020 §4–§9): one streaming pass over the file, then the testcases
/// read become executions.
/// </summary>
internal static partial class JUnitReader
{
    public const string Testsuites = "testsuites";
    public const string Testsuite = "testsuite";

    private const string Testcase = "testcase";
    private const string TeardownError = "failed on teardown with ";

    /// <summary>Reads the file into the session.</summary>
    /// <returns>
    /// <see langword="null"/> when read; otherwise the root element's name, which is not JUnit.
    /// </returns>
    public static string? Read(
        string path,
        Stream stream,
        ImportContext context,
        TestSessionBuilder session,
        List<Diagnostic> diagnostics,
        CancellationToken cancellationToken)
    {
        using XmlReader reader = ResultXml.CreateReader(stream);
        reader.MoveToContent();

        if (reader.LocalName is not (Testsuites or Testsuite))
            return reader.LocalName;

        Document document = Scan(path, reader, diagnostics, cancellationToken);

        (DateTime? startedAt, DateTime? endedAt) = SessionBounds(document);
        session.WithStartedAt(startedAt).WithEndedAt(endedAt);

        List<Case> cases = WithoutTeardownErrors(document.Cases);
        IReadOnlyList<Attempt> attempts = Attempts.Number(cases.Select(c => c.Group));
        for (int i = 0; i < cases.Count; i++)
            session.AddExecution(Execution(cases[i], attempts[i], context));

        return null;
    }

    // One pass, no recursion: suites are tracked on an explicit stack, so depth can't overflow it.
    private static Document Scan(string path, XmlReader reader, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        Document document = new();

        // A null entry stands for testsuites, which holds testcases with no suite.
        Stack<Suite?> open = new();
        int index = 0;

        bool more = true;
        while (more)
        {
            if (reader.NodeType == XmlNodeType.Element)
            {
                // Every element met here is the root or a direct child of an open suite: anything
                // else was skipped whole.
                string name = reader.LocalName;
                if (name == Testsuites && open.Count == 0)
                {
                    if (!reader.IsEmptyElement)
                        open.Push(null);
                }
                else if (name == Testsuite)
                {
                    Suite suite = new(
                        reader.GetAttribute("name", string.Empty)?.Trim() ?? string.Empty,
                        open.Count > 0 ? open.Peek() : null,
                        ResultTimestamps.Parse(reader.GetAttribute("timestamp", string.Empty)),
                        Seconds(reader.GetAttribute("time", string.Empty)));
                    document.Suites.Add(suite);
                    if (!reader.IsEmptyElement)
                        open.Push(suite);
                }
                else if (name == Testcase && open.Count > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    Suite? suite = open.Peek();
                    if (suite is null)
                        document.CaseOutsideSuite = true;
                    else
                        suite.HasTestcase = true;

                    int line = LineOf(reader);
                    if (ReadTestcase(reader, suite) is { } read)
                        document.Cases.Add(read);
                    else
                        diagnostics.Add(ImportDiagnostics.TestcaseSkipped(path, index, "it has no name.", line));

                    index++;
                }
                else
                {
                    // Unknown elements are ignored with their content, and so are properties and
                    // output, never read into memory.
                    reader.Skip();
                    more = !reader.EOF;
                    continue;
                }
            }
            else if (reader.NodeType == XmlNodeType.EndElement && open.Count > 0)
            {
                open.Pop();
            }

            more = reader.Read();
        }

        return document;
    }

    // Leaves the reader on the testcase's end tag, or on the testcase when it is empty.
    private static Case? ReadTestcase(XmlReader reader, Suite? suite)
    {
        string? rawName = reader.GetAttribute("name", string.Empty);
        string? className = reader.GetAttribute("classname", string.Empty);
        string? file = reader.GetAttribute("file", string.Empty);
        TimeSpan? duration = Seconds(reader.GetAttribute("time", string.Empty));
        DateTime? startedAt = ResultTimestamps.Parse(reader.GetAttribute("timestamp", string.Empty));

        Result? first = null;
        bool failure = false, error = false, skipped = false;

        if (!reader.IsEmptyElement)
        {
            int depth = reader.Depth;
            bool more = reader.Read();
            while (more && !(reader.NodeType == XmlNodeType.EndElement && reader.Depth == depth))
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == depth + 1)
                {
                    switch (reader.LocalName)
                    {
                        case "failure" or "error":
                            bool isError = reader.LocalName == "error";
                            failure |= !isError;
                            error |= isError;
                            Result result = ReadResult(reader, isError);
                            first ??= result;
                            break;
                        case "skipped":
                            skipped = true;
                            break;
                        default:
                            // TODO(spec 020 phase 2): Surefire's flaky* and rerun* attempts (§7.1).
                            break;
                    }
                }

                if (reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement)
                {
                    reader.Skip();
                    more = !reader.EOF;
                }
                else
                {
                    more = reader.Read();
                }
            }
        }

        string? name = Trimmed(rawName);
        if (name is null)
            return null;

        string? @class = Trimmed(className) ?? ClassFallback(suite);
        bool teardownOnly = error && !failure && !skipped
            && first?.Message?.StartsWith(TeardownError, StringComparison.Ordinal) == true;

        return new Case(
            new Group(suite, file, @class, name),
            rawName!,
            file,
            duration,
            startedAt,
            first,
            skipped,
            teardownOnly);
    }

    // Reads the failure's attributes; leaves the reader on the element so the caller skips past it.
    // The text is read from a subtree reader, which never moves the outer reader past the element.
    private static Result ReadResult(XmlReader reader, bool isError)
    {
        string? type = Trimmed(reader.GetAttribute("type", string.Empty));
        if (type is not null
            && (type.Equals("failure", StringComparison.OrdinalIgnoreCase) || type.Equals("error", StringComparison.OrdinalIgnoreCase)))
        {
            // Some writers put the element's name there, which is no type.
            type = null;
        }

        string? message = reader.GetAttribute("message", string.Empty);
        if (string.IsNullOrWhiteSpace(message))
            message = null;

        string? text = null;
        if (!reader.IsEmptyElement)
        {
            StringBuilder builder = new();
            using XmlReader inner = reader.ReadSubtree();
            while (inner.Read())
            {
                if (inner.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                    builder.Append(inner.Value);
            }

            text = Trimmed(builder.ToString());
        }

        return new Result(isError, type, message, text);
    }

    // pytest writes a test that fails in its call and errors in teardown as two testcases. The
    // second is the same run, not a retry (§7.2).
    private static List<Case> WithoutTeardownErrors(List<Case> cases)
    {
        HashSet<Group> seen = [];
        List<Case> kept = [];
        foreach (Case c in cases)
        {
            if (!seen.Add(c.Group) && c.TeardownOnly)
                continue;

            kept.Add(c);
        }

        return kept;
    }

    private static TestExecution Execution(Case c, Attempt attempt, ImportContext context)
    {
        TestExecutionBuilder execution = new TestExecutionBuilder()
            .WithIdentity(Identity(c, context, out string? target))
            .WithTarget(target)
            .WithAttempt(attempt.Number, attempt.Origin)
            .WithRepositoryRoot(context.RepositoryRoot)
            .WithStartedAt(c.StartedAt);

        if (c.Result is { } result)
        {
            execution
                .WithOutcome(TestOutcome.Failed)
                .WithDuration(c.Duration)
                .WithException(result.Type, result.Message, result.Text);
        }
        else if (c.Skipped)
        {
            // Writers put time="0" on tests that never ran; 0 is no placeholder (Spec 001 §2).
            execution.WithOutcome(TestOutcome.Skipped);
        }
        else
        {
            execution.WithOutcome(TestOutcome.Passed).WithDuration(c.Duration);
        }

        return execution.Build();
    }

    private static TestIdentity Identity(Case c, ImportContext context, out string? target)
    {
        TestIdentityBuilder identity;
        target = null;

        if (DotNetSuiteOf(c.Group.Suite) is { } dotNet)
        {
            // Only xUnit's own writers name the binary by its full path, and only they escape
            // the display name once more (§5.2).
            DisplayNameEscaping escaping = SourcePaths.IsRooted(dotNet.Name) ? DisplayNameEscaping.Backslash : DisplayNameEscaping.None;
            ResultName name = TestNames.FromResult(c.Group.Class, c.Group.Name, escaping);
            DotNetOutput output = DotNetOutputs.Parse(dotNet.Name);

            identity = ResultIdentities.Builder(name, c.RawName, escaping, context.Fingerprints).WithAssembly(output.Assembly);
            target = output.Target;
        }
        else
        {
            // Outside .NET, the .NET case rules would read titles as cases (§5.1 step 4).
            string runName = Whitespace().Replace(c.Group.Class is null ? c.Group.Name : c.Group.Class + "." + c.Group.Name, " ");
            identity = ResultIdentities.Builder(new ResultName(runName, MethodRecovered: false), c.RawName, DisplayNameEscaping.None, fingerprints: null, parseCase: false);
        }

        return identity.WithSource(SourcePaths.RepoRelative(c.File, context.RepositoryRoot)).Build();
    }

    // The first enclosing suite named after a binary, however deep (§2).
    private static Suite? DotNetSuiteOf(Suite? suite)
    {
        for (Suite? s = suite; s is not null; s = s.Parent)
        {
            if (IsBinary(s.Name))
                return s;
        }

        return null;
    }

    // The nearest suite name that is neither a binary nor a path (§5.1 step 2).
    private static string? ClassFallback(Suite? suite)
    {
        for (Suite? s = suite; s is not null; s = s.Parent)
        {
            if (s.Name.Length > 0 && !IsBinary(s.Name) && s.Name.IndexOfAny(['/', '\\']) < 0)
                return s.Name;
        }

        return null;
    }

    private static bool IsBinary(string name) =>
        name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    // The session's bounds hold only when every leaf suite gives them (§8): a bound over some
    // tests only would be wrong.
    private static (DateTime? StartedAt, DateTime? EndedAt) SessionBounds(Document document)
    {
        List<Suite> leaves = [.. document.Suites.Where(s => s.HasTestcase)];
        if (leaves.Count == 0 || document.CaseOutsideSuite || leaves.Any(s => s.Timestamp is null))
            return (null, null);

        DateTime startedAt = leaves.Min(s => s.Timestamp!.Value);

        // Suites run in parallel: the one that started last isn't always the one that ended last.
        DateTime? endedAt = leaves.All(s => s.Duration is not null)
            ? leaves.Max(s => s.Timestamp!.Value + s.Duration!.Value)
            : null;

        return (startedAt, endedAt);
    }

    // Seconds, invariant culture, plain decimals or exponents. Anything unreadable, negative or
    // too large is absent, without a diagnostic (§8).
    internal static TimeSpan? Seconds(string? text)
    {
        if (text is null
            || !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double seconds)
            || !double.IsFinite(seconds)
            || seconds < 0)
        {
            return null;
        }

        // Checked after scaling, so 1e306 seconds is absent, not infinite.
        double milliseconds = Math.Round(seconds * 1000, 4, MidpointRounding.AwayFromZero);
        double ticks = Math.Round(milliseconds * TimeSpan.TicksPerMillisecond, MidpointRounding.AwayFromZero);
        if (!double.IsFinite(milliseconds) || ticks >= TimeSpan.MaxValue.Ticks)
            return null;

        // A -0 from rounding casts to 0.
        return TimeSpan.FromTicks((long)ticks);
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int LineOf(XmlReader reader) => reader is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    private sealed class Document
    {
        public List<Suite> Suites { get; } = [];

        public List<Case> Cases { get; } = [];

        public bool CaseOutsideSuite { get; set; }
    }

    // A testsuite element. Compared by reference: two suite elements with the same name are never
    // one attempt group (§7.2).
    private sealed class Suite(string name, Suite? parent, DateTime? timestamp, TimeSpan? duration)
    {
        public string Name { get; } = name;

        public Suite? Parent { get; } = parent;

        public DateTime? Timestamp { get; } = timestamp;

        public TimeSpan? Duration { get; } = duration;

        public bool HasTestcase { get; set; }
    }

    // What makes testcases one test's attempts (§7.2): the suite element, the file attribute, and
    // the class and name as read, before any parsing.
    private readonly record struct Group(Suite? Suite, string? File, string? Class, string Name);

    private sealed record Result(bool IsError, string? Type, string? Message, string? Text);

    private sealed record Case(
        Group Group,
        string RawName,
        string? File,
        TimeSpan? Duration,
        DateTime? StartedAt,
        Result? Result,
        bool Skipped,
        bool TeardownOnly);
}
