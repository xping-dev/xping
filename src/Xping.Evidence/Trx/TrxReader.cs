// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Xml;
using Xping.Core.Diagnostics;
using Xping.Evidence.Results;
using Xping.Session.Identity;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;

namespace Xping.Evidence.Trx;

/// <summary>
/// The TRX format itself (Spec 021 §4–§9): one streaming pass over the file, then the leaf results
/// read are joined to their definitions and become executions.
/// </summary>
internal static class TrxReader
{
    public const string TestRun = "TestRun";

    private const string UnitTestResult = "UnitTestResult";

    // What the element being read sits in. Elements outside these are skipped with their content.
    private enum Scope
    {
        Run,
        Summary,
        RunInfos,
        Results,
        Result,
        InnerResults,
        Output,
        Definitions,
        Definition,
    }

    /// <summary>Reads the file into the session.</summary>
    /// <returns>
    /// <see langword="null"/> when read; otherwise the root element's name, which is not TRX.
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

        if (reader.LocalName != TestRun)
            return reader.LocalName;

        Document document = Scan(reader, cancellationToken);

        DateTime? startedAt = document.Start;
        DateTime? endedAt = document.Finish is { } finish && (startedAt is null || finish >= startedAt) ? document.Finish : null;
        session.WithStartedAt(startedAt).WithEndedAt(endedAt);

        List<(int Index, Diagnostic Diagnostic)> skipped = [.. document.Ignored.Select(i => (i.Index, ImportDiagnostics.ResultSkipped(path, i.Index, $"its kind, {i.Kind}, is not read.", i.Line)))];

        // When no definition names its binary's path, storage stands in for all of them (§5.3), so
        // one file never spells one assembly two ways.
        bool useStorage = !document.Definitions.Values.Any(d => !string.IsNullOrWhiteSpace(d.CodeBase));

        bool partial = document.SummaryAborted || document.HostCrashed;
        foreach (Leaf leaf in document.Leaves)
        {
            partial |= IsStopped(leaf.Outcome);

            if (Skip(leaf, document, useStorage) is { } reason)
            {
                skipped.Add((leaf.Index, ImportDiagnostics.ResultSkipped(path, leaf.Index, reason, leaf.Line)));
                continue;
            }

            session.AddExecution(Execution(leaf, document.Definitions[leaf.TestId!], useStorage, context));
        }

        if (partial)
            session.WithState(Session.Models.TestSessionState.Partial);

        diagnostics.AddRange(skipped.OrderBy(s => s.Index).Select(s => s.Diagnostic));
        return null;
    }

    // One pass, no recursion: scopes and open results are tracked on explicit stacks, so nested
    // inner results can't overflow the call stack.
    private static Document Scan(XmlReader reader, CancellationToken cancellationToken)
    {
        Document document = new();
        if (reader.IsEmptyElement)
            return document;

        Stack<Scope> scopes = new();
        Stack<Frame> results = new();
        Definition? definition = null;
        int index = 0;

        scopes.Push(Scope.Run);
        bool more = reader.Read();
        while (more)
        {
            if (reader.NodeType == XmlNodeType.EndElement)
            {
                switch (scopes.Pop())
                {
                    case Scope.Result:
                        Finish(results.Pop(), document);
                        break;
                    case Scope.Definition:
                        Add(definition!, document);
                        definition = null;
                        break;
                }

                more = reader.Read();
                continue;
            }

            if (reader.NodeType != XmlNodeType.Element)
            {
                more = reader.Read();
                continue;
            }

            string name = reader.LocalName;
            Scope? enter = null;
            switch (scopes.Peek())
            {
                case Scope.Run when name == "Times":
                    document.Start = ResultTimestamps.Parse(reader.GetAttribute("start"));
                    document.Finish = ResultTimestamps.Parse(reader.GetAttribute("finish"));
                    break;
                case Scope.Run when name == "Results":
                    enter = Scope.Results;
                    break;
                case Scope.Run when name == "TestDefinitions":
                    enter = Scope.Definitions;
                    break;
                case Scope.Run when name == "ResultSummary":
                    document.SummaryAborted |= string.Equals(reader.GetAttribute("outcome"), "Aborted", StringComparison.OrdinalIgnoreCase);
                    enter = Scope.Summary;
                    break;
                case Scope.Summary when name == "RunInfos":
                    enter = Scope.RunInfos;
                    break;
                case Scope.RunInfos when name == "RunInfo":
                    if (string.Equals(reader.GetAttribute("outcome"), "Error", StringComparison.OrdinalIgnoreCase))
                    {
                        // The text is matched, never kept: it can name the machine (§9).
                        document.HostCrashed |= !IsFailedTestsLine(ChildTexts(reader).GetValueOrDefault("Text"));
                        more = reader.Read();
                        continue;
                    }

                    break;
                case Scope.Results or Scope.InnerResults:
                    cancellationToken.ThrowIfCancellationRequested();
                    Frame? parent = results.Count > 0 ? results.Peek() : null;
                    parent?.HasChild = true;

                    if (name != UnitTestResult)
                    {
                        // Ordered, generic and web tests: ignored with whatever they hold (§4.3).
                        document.Ignored.Add(new Ignored(index++, name, LineOf(reader)));
                        break;
                    }

                    Frame frame = ReadFrame(reader, index++, parent);
                    if (reader.IsEmptyElement)
                    {
                        Finish(frame, document);
                    }
                    else
                    {
                        results.Push(frame);
                        enter = Scope.Result;
                    }

                    break;
                case Scope.Result when name == "Output":
                    enter = Scope.Output;
                    break;
                case Scope.Result when name == "InnerResults":
                    enter = Scope.InnerResults;
                    break;
                case Scope.Output when name == "ErrorInfo":
                    Dictionary<string, string> texts = ChildTexts(reader);
                    Frame open = results.Peek();
                    open.Message = texts.GetValueOrDefault("Message");
                    open.StackTrace = texts.GetValueOrDefault("StackTrace");
                    more = reader.Read();
                    continue;
                case Scope.Definitions when name == "UnitTest":
                    definition = new Definition(reader.GetAttribute("id"), reader.GetAttribute("storage"));
                    if (reader.IsEmptyElement)
                    {
                        Add(definition, document);
                        definition = null;
                    }
                    else
                    {
                        enter = Scope.Definition;
                    }

                    break;
                case Scope.Definition when name == "TestMethod":
                    definition!.HasMethod = true;
                    definition.ClassName = reader.GetAttribute("className");
                    definition.Method = reader.GetAttribute("name");
                    definition.CodeBase = reader.GetAttribute("codeBase");
                    break;
            }

            if (enter is { } scope && !reader.IsEmptyElement)
            {
                scopes.Push(scope);
                more = reader.Read();
                continue;
            }

            if (enter is not null || reader.IsEmptyElement)
            {
                more = reader.Read();
                continue;
            }

            // Unknown elements, output, attachments and run text are skipped with their content,
            // never read into memory.
            reader.Skip();
            more = !reader.EOF;
        }

        return document;
    }

    private static Frame ReadFrame(XmlReader reader, int index, Frame? parent) => new(
        index,
        LineOf(reader),
        Trimmed(reader.GetAttribute("testId")) ?? parent?.TestId,
        reader.GetAttribute("testName"),
        reader.GetAttribute("outcome"),
        reader.GetAttribute("duration"),
        reader.GetAttribute("startTime"));

    // Only leaves are executions: a parent's outcome, duration and failure summarize its children (§7).
    private static void Finish(Frame frame, Document document)
    {
        if (!frame.HasChild)
            document.Leaves.Add(new Leaf(frame.Index, frame.Line, frame.TestId, frame.TestName, frame.Outcome, frame.Duration, frame.StartTime, frame.Message, frame.StackTrace));
    }

    private static void Add(Definition definition, Document document)
    {
        if (Trimmed(definition.Id) is not { } id)
            return;

        if (!document.Definitions.TryGetValue(id, out Definition? first))
        {
            document.Definitions.Add(id, definition);
            return;
        }

        // The first can't be trusted over the second (§5.1).
        first.Conflict |= first.HasMethod != definition.HasMethod
            || !string.Equals(first.ClassName, definition.ClassName, StringComparison.Ordinal)
            || !string.Equals(first.Method, definition.Method, StringComparison.Ordinal)
            || !string.Equals(first.CodeBase, definition.CodeBase, StringComparison.Ordinal);
        first.StorageDiffers |= !string.Equals(first.Storage, definition.Storage, StringComparison.Ordinal);
    }

    private static string? Skip(Leaf leaf, Document document, bool useStorage)
    {
        if (leaf.TestId is null || !document.Definitions.TryGetValue(leaf.TestId, out Definition? definition))
            return "it names no test definition.";

        if (definition.Conflict || (useStorage && definition.StorageDiffers))
            return "its test definition is given twice, differently.";

        if (!definition.HasMethod || Trimmed(definition.ClassName) is null || Trimmed(definition.Method) is null)
            return "its test definition names no test method.";

        return OutcomeOf(leaf.Outcome) is null ? "its outcome is unknown." : null;
    }

    private static TestExecution Execution(Leaf leaf, Definition definition, bool useStorage, ImportContext context)
    {
        ResultName name = TestNames.FromResult(Trimmed(definition.ClassName), Trimmed(definition.Method), DisplayNameEscaping.None);
        DotNetOutput output = DotNetOutputs.Parse(useStorage ? definition.Storage : definition.CodeBase);

        TestIdentity identity = ResultIdentities.Builder(name, leaf.TestName, DisplayNameEscaping.None, context.Fingerprints)
            .WithAssembly(output.Assembly)
            .Build();

        TestOutcome outcome = OutcomeOf(leaf.Outcome)!.Value;
        TestExecutionBuilder execution = new TestExecutionBuilder()
            .WithIdentity(identity)
            .WithTarget(output.Target)
            .WithAttempt(1, AttemptOrigin.Initial)
            .WithRepositoryRoot(context.RepositoryRoot)
            .WithOutcome(outcome);

        // Hosts write zeros or the scheduling time for tests that never ran (§8).
        if (outcome is not (TestOutcome.Skipped or TestOutcome.NotExecuted))
        {
            execution
                .WithDuration(TrxDurations.Parse(leaf.Duration))
                .WithStartedAt(ResultTimestamps.Parse(leaf.StartTime));
        }

        // TRX has no exception type, and a skip reason in ErrorInfo is no failure (§6.2).
        string? message = string.IsNullOrWhiteSpace(leaf.Message) ? null : leaf.Message;
        string? trace = Trimmed(leaf.StackTrace);
        if (outcome is TestOutcome.Failed or TestOutcome.Timeout && (message is not null || trace is not null))
            execution.WithException(exceptionType: null, message, trace);

        return execution.Build();
    }

    // §6.1.
    private static TestOutcome? OutcomeOf(string? outcome) => outcome?.Trim().ToUpperInvariant() switch
    {
        "PASSED" or "PASSEDBUTRUNABORTED" => TestOutcome.Passed,
        "FAILED" or "ERROR" => TestOutcome.Failed,
        "TIMEOUT" => TestOutcome.Timeout,
        "NOTEXECUTED" => TestOutcome.Skipped,
        "INCONCLUSIVE" or "WARNING" or "COMPLETED" => TestOutcome.Inconclusive,
        "NOTRUNNABLE" or "ABORTED" or "DISCONNECTED" or "INPROGRESS" or "PENDING" => TestOutcome.NotExecuted,
        _ => null,
    };

    // A leaf that shows the run stopped before it finished (§9).
    private static bool IsStopped(string? outcome) => outcome?.Trim().ToUpperInvariant()
        is "ABORTED" or "DISCONNECTED" or "PASSEDBUTRUNABORTED" or "INPROGRESS" or "PENDING";

    // Two RunInfo errors only say tests failed, which is no crash (§9): xUnit's VSTest adapter echoes
    // each failed test ("[xUnit.net 00:00:00.27]     Acme.Shop.Tests.CartTests.TotalIsWrong [FAIL]"),
    // and Microsoft.Testing.Platform gives its exit code 2, at least one test failed. Anything else,
    // other exit codes and xUnit's fatal errors included, is.
    private static bool IsFailedTestsLine(string? text) =>
        text is not null
        && ((text.StartsWith("[xUnit.net ", StringComparison.Ordinal) && text.TrimEnd().EndsWith(" [FAIL]", StringComparison.Ordinal))
            || text.StartsWith("Exit code indicates failure: '2'.", StringComparison.Ordinal));

    // The text of each direct child, by name. Read from a subtree reader, which leaves the outer
    // reader on the element's end tag, or on the element when it is empty.
    private static Dictionary<string, string> ChildTexts(XmlReader reader)
    {
        Dictionary<string, StringBuilder> texts = new(StringComparer.Ordinal);
        if (!reader.IsEmptyElement)
        {
            using XmlReader inner = reader.ReadSubtree();
            StringBuilder? child = null;
            while (inner.Read())
            {
                if (inner.Depth == 1 && inner.NodeType is XmlNodeType.Element or XmlNodeType.EndElement)
                {
                    child = inner.NodeType == XmlNodeType.Element && !inner.IsEmptyElement && !texts.ContainsKey(inner.LocalName)
                        ? texts[inner.LocalName] = new StringBuilder()
                        : null;
                    continue;
                }

                if (child is not null && inner.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace)
                    child.Append(inner.Value);
            }
        }

        return texts.ToDictionary(t => t.Key, t => t.Value.ToString(), StringComparer.Ordinal);
    }

    private static string? Trimmed(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static int LineOf(XmlReader reader) => reader is IXmlLineInfo info && info.HasLineInfo() ? info.LineNumber : 0;

    private sealed class Document
    {
        public DateTime? Start { get; set; }

        public DateTime? Finish { get; set; }

        public bool SummaryAborted { get; set; }

        public bool HostCrashed { get; set; }

        public List<Leaf> Leaves { get; } = [];

        public List<Ignored> Ignored { get; } = [];

        // Ids are GUIDs: compared ignoring case (§5.1).
        public Dictionary<string, Definition> Definitions { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    // A UnitTestResult still open.
    private sealed class Frame(int index, int line, string? testId, string? testName, string? outcome, string? duration, string? startTime)
    {
        public int Index { get; } = index;

        public int Line { get; } = line;

        public string? TestId { get; } = testId;

        public string? TestName { get; } = testName;

        public string? Outcome { get; } = outcome;

        public string? Duration { get; } = duration;

        public string? StartTime { get; } = startTime;

        public string? Message { get; set; }

        public string? StackTrace { get; set; }

        public bool HasChild { get; set; }
    }

    private sealed record Leaf(
        int Index,
        int Line,
        string? TestId,
        string? TestName,
        string? Outcome,
        string? Duration,
        string? StartTime,
        string? Message,
        string? StackTrace);

    private sealed record Ignored(int Index, string Kind, int Line);

    private sealed class Definition(string? id, string? storage)
    {
        public string? Id { get; } = id;

        public string? Storage { get; } = storage;

        public bool HasMethod { get; set; }

        public string? ClassName { get; set; }

        public string? Method { get; set; }

        public string? CodeBase { get; set; }

        public bool Conflict { get; set; }

        public bool StorageDiffers { get; set; }
    }
}
