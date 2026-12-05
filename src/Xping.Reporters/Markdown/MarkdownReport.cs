// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Reporters.Comment;
using Xping.Reporters.Layout;
using Xping.Session.Models.Runs;
using static Xping.Reporters.Layout.ReportWords;

namespace Xping.Reporters.Markdown;

/// <summary>Where a Markdown report is shown (Spec 036 §5).</summary>
internal enum MarkdownMedium
{
    /// <summary>The PR/MR comment (Spec 035).</summary>
    Comment,

    /// <summary>The CI job summary (Spec 036 §5).</summary>
    Summary,
}

/// <summary>
/// The Markdown body of the PR/MR comment and of the job summary (Spec 035 §4–§8, Spec 036 §5): the
/// same sections, counts and hints as the text report, in Markdown that renders inert, within one
/// size budget. Reads the result and nothing else, so the same result always gives the same bytes.
/// </summary>
internal static class MarkdownReport
{
    /// <summary>The first line of every comment body: how the publisher finds Xping's own comment.</summary>
    public const string Marker = "<!-- xping:check -->";

    /// <summary>The footer's feedback link (pre-spec §11.10). A link a reader may click, never a call Xping makes.</summary>
    public const string FeedbackUrl = "https://github.com/xping-dev/xping/discussions";

    /// <summary>The longest body, in UTF-16 code units: under GitHub's 65 536, the smallest limit.</summary>
    public const int BodyBudget = 60_000;

    /// <summary>The longest string taken from the result, in UTF-16 code units, before escaping (§2).</summary>
    internal const int MaxValueLength = 200;

    /// <summary>Room kept for the truncation note and the close of a collapsed section (§8.3).</summary>
    internal const int Reserve = 400;

    internal const int MaxNotes = 10;
    internal const int MaxSignals = 5;
    internal const int MaxAddedSuppressions = 5;
    internal const int MaxEvidence = 10;
    internal const int MaxFailingTests = 20;
    internal const int MaxExpectationsPerClass = 5;
    internal const int MaxExpectations = 25;
    internal const int MaxInfo = 20;
    internal const int MaxOtherSuppressed = 20;

    private const string ClassUnderTestKey = "classUnderTest";
    private const string Ellipsis = "…";

    /// <summary>Which body <paramref name="result"/> gets (§3).</summary>
    /// <param name="result">The result.</param>
    /// <returns>The kind.</returns>
    public static CommentKind KindOf(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (result.Outcome == CheckOutcome.Error)
            return CommentKind.Error;

        // A rule that crashed with no findings left must not look all clear.
        return result.Findings.Count == 0 && result.Suppressed.Count == 0 && !HasRuleFailure(result)
            ? CommentKind.Clean
            : CommentKind.Report;
    }

    /// <summary>Renders the body of <paramref name="result"/> for <paramref name="provider"/>.</summary>
    /// <param name="result">The result.</param>
    /// <param name="provider">The provider the body goes to; it picks the dialect (Spec 035 §11).</param>
    /// <param name="medium">Where the body is shown: the comment or the job summary (Spec 036 §5).</param>
    /// <returns>The body.</returns>
    /// <remarks>TODO(spec 051): the relay notice line in the frame (<c>CommentRelay</c>, Spec 051 §6).</remarks>
    public static string Render(CheckResult result, CiProvider provider, MarkdownMedium medium)
    {
        ArgumentNullException.ThrowIfNull(result);
        IMarkdownDialect dialect = MarkdownDialects.For(provider);
        CommentKind kind = KindOf(result);
        var report = new Renderer(result, dialect, medium);

        string title = "### " + report.Title(kind);
        List<string> top = [medium == MarkdownMedium.Comment ? Marker + "\n" + title : title];
        switch (kind)
        {
            case CommentKind.Error:
                top.Add(report.ErrorSentence());
                break;
            case CommentKind.Clean:
                string first = string.Join(' ', new[] { report.Subject(), report.What(), "Nothing to report." }.OfType<string>());
                top.Add(dialect.Small(first));
                break;
            default:
                top.Add(report.Summary());
                if (report.Header() is { } header)
                    top.Add(header);
                break;
        }

        if (report.Notes() is { } notes)
            top.Add(notes);
        if (kind == CommentKind.Report)
            top.AddRange(report.AddedSuppressions());

        string footer = dialect.Small($"Xping {MarkdownText.Escape(Cut(result.Producer.Version))} · [Feedback]({FeedbackUrl})");

        List<string> blocks = [.. top];
        if (kind == CommentKind.Report)
        {
            int frame = Length([.. top, footer]);
            var middle = new Middle(BodyBudget - frame - Reserve);
            report.Sections(middle);
            report.OtherSuppressed(middle);
            blocks.AddRange(middle.Blocks);

            if (middle.DetailsOpen)
                blocks.Add(dialect.DetailsClose());
            if (report.NotShown(middle) is { } note)
                blocks.Add(note);
        }

        blocks.Add(footer);
        return Join(blocks);
    }

    private static bool HasRuleFailure(CheckResult result) =>
        result.Diagnostics.Any(diagnostic => diagnostic.Code == DiagnosticCodes.RuleFailed);

    private static string Join(IEnumerable<string> blocks) => string.Join("\n\n", blocks) + "\n";

    private static int Length(IReadOnlyList<string> blocks) => blocks.Sum(block => block.Length) + (2 * (blocks.Count - 1)) + 1;

    /// <summary>Cuts a value at <see cref="MaxValueLength"/> with <c>…</c>, never inside a surrogate pair (§2).</summary>
    internal static string Cut(string value)
    {
        if (value.Length <= MaxValueLength)
            return value;

        int cut = MaxValueLength - 1;
        if (char.IsHighSurrogate(value[cut - 1]))
            cut--;
        return value[..cut] + Ellipsis;
    }

    // Text with code spans: FindingText's cut keeps a span whole or drops it.
    private static string Sentence(string text) => MarkdownText.Inline(FindingText.Sentence(text));

    private static string CodeOf(string value) => MarkdownText.Code(Cut(value));

    private static string ShortSha(string sha) => MarkdownText.Code(sha.Length > 7 ? sha[..7] : sha);

    /// <summary>
    /// The finding blocks after the frame, added while they fit (§8.3). The first block that doesn't
    /// fit stops it: nothing after is added, so the order stays the reviewer's priority order.
    /// Headings wait until the first block under them goes in, so a section with nothing shown has none.
    /// </summary>
    private sealed class Middle(int available)
    {
        private readonly List<(string Block, bool OpensDetails)> _pendingSection = [];
        private string? _pendingGroup;
        private int _used;
        private bool _sectionDetails;

        public List<string> Blocks { get; } = [];

        public bool Stopped { get; private set; }

        public bool DetailsOpen { get; private set; }

        public int ShownFindings { get; private set; }

        public int ShownSuppressed { get; private set; }

        public int AccountedFindings { get; private set; }

        public int AccountedSuppressed { get; private set; }

        public void BeginSection(string heading, string? detailsOpen)
        {
            _pendingSection.Clear();
            _pendingSection.Add((heading, false));
            if (detailsOpen is not null)
                _pendingSection.Add((detailsOpen, true));
            _pendingGroup = null;
            _sectionDetails = false;
        }

        public void BeginGroup(string heading) => _pendingGroup = heading;

        public void Finding(string block, bool suppressed)
        {
            if (!TryAdd(block, withGroup: true))
                return;
            if (suppressed)
                ShownSuppressed++;
            else
                ShownFindings++;
        }

        /// <summary>A cap line: the findings it counts are accounted for, though not shown.</summary>
        public void Cap(string line, int findings, bool suppressed)
        {
            if (!TryAdd(line, withGroup: false))
                return;
            if (suppressed)
                AccountedSuppressed += findings;
            else
                AccountedFindings += findings;
        }

        public void EndSection(string detailsClose)
        {
            _pendingSection.Clear();
            _pendingGroup = null;

            // Not closed here when it doesn't fit: the reserve closes it at the end.
            if (_sectionDetails && DetailsOpen && TryAdd(detailsClose, withGroup: false))
                DetailsOpen = false;
        }

        private bool TryAdd(string block, bool withGroup)
        {
            if (Stopped)
                return false;

            int cost = block.Length + 2 + _pendingSection.Sum(pending => pending.Block.Length + 2);
            if (withGroup && _pendingGroup is not null)
                cost += _pendingGroup.Length + 2;

            if (_used + cost > available)
            {
                Stopped = true;
                return false;
            }

            foreach ((string pending, bool opensDetails) in _pendingSection)
            {
                Blocks.Add(pending);
                if (opensDetails)
                {
                    DetailsOpen = true;
                    _sectionDetails = true;
                }
            }

            _pendingSection.Clear();
            if (withGroup && _pendingGroup is not null)
            {
                Blocks.Add(_pendingGroup);
                _pendingGroup = null;
            }

            Blocks.Add(block);
            _used += cost;
            return true;
        }
    }

    private sealed class Renderer(CheckResult result, IMarkdownDialect dialect, MarkdownMedium medium)
    {
        private readonly bool _hints = result.Policy?.Authorship != Authorship.Agent;

        // ---- Title and summary (§5.1, §5.2) ----

        public string Title(CommentKind kind)
        {
            (ReportEmoji emoji, string words) = kind switch
            {
                CommentKind.Error => (ReportEmoji.Fail, "check failed"),
                CommentKind.Clean => (ReportEmoji.Pass, "no findings"),
                _ when HasRuleFailure(result) => (ReportEmoji.Warning, "check incomplete"),
                _ => result.Outcome switch
                {
                    CheckOutcome.Block => (ReportEmoji.Fail, "blocked"),
                    CheckOutcome.Warn => (ReportEmoji.Warning, "passed with warnings"),
                    _ => (ReportEmoji.Pass, "passed"),
                },
            };
            return $"{dialect.Emoji(emoji)} Xping: {words}";
        }

        public string Summary()
        {
            string counts = CountList(ReportCounts.Of(result));
            return dialect.Bold(counts.Length > 0
                ? counts + "."
                : "No findings; " + Plural(NoteDiagnostics().Count(), "check note") + ".");
        }

        public string ErrorSentence()
        {
            string what = result.ExitCode switch
            {
                ExitCodes.InputError => "Invalid input",
                ExitCodes.InternalError => "Internal error",
                _ => "Check failed",
            };
            string head = result.Inputs.Head is { } h ? " on head " + ShortSha(Cut(h.Sha)) : string.Empty;
            string sentence = $"{what} (exit {Number(result.ExitCode)}){head}. The job log has the details.";
            return medium == MarkdownMedium.Comment
                ? sentence + " Earlier findings in this comment are out of date."
                : (Subject() is { } subject ? subject + " " : string.Empty) + sentence;
        }

        // ---- Header (§5.2) ----

        /// <summary>
        /// The summary's first sentence (Spec 036 §5): the run page isn't the PR, so it names what ran.
        /// Null in the comment and outside <c>mode: ci</c>.
        /// </summary>
        public string? Subject()
        {
            if (medium != MarkdownMedium.Summary || result.Mode != CheckMode.Ci)
                return null;

            CheckInputs inputs = result.Inputs;
            string? repository = inputs.Repository is { } repo ? CodeOf(repo) : null;
            if (inputs.PullRequest is { } pr)
                return "Pull request #" + Number(pr.Number) + (repository is null ? string.Empty : " in " + repository) + ".";

            string word = EventWord(inputs.Event);
            if (repository is null)
                return word + ".";
            return word + (inputs.Event == RunEvent.Push ? " to " : " in ") + repository + ".";
        }

        public string? What()
        {
            CheckInputs inputs = result.Inputs;
            if (inputs.Head is not { } head)
                return null;

            string? headName = inputs.PullRequest?.HeadBranch ?? head.Ref;
            string text = "Head " + ShortSha(Cut(head.Sha)) + (headName is null ? string.Empty : $" ({CodeOf(headName)})");
            if (inputs.Base is { } @base)
            {
                string? baseName = inputs.PullRequest?.BaseBranch ?? @base.Ref;
                text += " against " + (baseName is null ? string.Empty : CodeOf(baseName) + " ") + ShortSha(Cut(@base.Sha));
            }

            return text + ".";
        }

        public string? Header()
        {
            List<string> lines = [];
            string first = string.Join(' ', new[] { Subject(), What(), Inputs(result) }.Where(part => !string.IsNullOrEmpty(part)));
            if (first.Length > 0)
                lines.Add(dialect.Small(first));

            if (result.Policy is { } policy)
            {
                string? signals = null;
                if (policy.Signals.Count > 0)
                {
                    signals = string.Join(
                        "; ",
                        policy.Signals.Take(MaxSignals).Select(signal => MarkdownText.Inline(WithoutFinalPeriod(FindingText.Sentence(signal.Text)))));
                    if (policy.Signals.Count > MaxSignals)
                        signals += $"; and {Number(policy.Signals.Count - MaxSignals)} more";
                }

                if (Policy(policy, signals) is { } line)
                    lines.Add(dialect.Small(line));
            }

            return lines.Count == 0 ? null : string.Join(dialect.LineBreak(), lines);
        }

        // ---- Check notes (§5.2, §6.3) ----

        public string? Notes()
        {
            Diagnostic[] notes = [.. NoteDiagnostics()];
            if (notes.Length == 0)
                return null;

            List<string> lines =
            [
                .. notes.Take(MaxNotes).Select(diagnostic =>
                    "> " + dialect.Emoji(diagnostic.Severity == DiagnosticSeverity.Error ? ReportEmoji.Fail : ReportEmoji.Warning)
                    + " " + DiagnosticLocation(diagnostic) + Sentence(diagnostic.Message)),
            ];
            if (notes.Length > MaxNotes)
                lines.Add($"> … and {Number(notes.Length - MaxNotes)} more notes in the job log.");
            return string.Join(dialect.LineBreak(), lines);
        }

        // ---- Suppressions added in this change (§5.5): part of the frame ----

        public List<string> AddedSuppressions()
        {
            ReportedFinding[] added = [.. result.Suppressed.Where(IsAdded)];
            if (added.Length == 0)
                return [];

            List<string> blocks =
            [
                $"#### {dialect.Emoji(ReportEmoji.Warning)} Suppressions added in this change ({Number(added.Length)})",
                .. added.Take(MaxAddedSuppressions).Select(finding => SuppressedBlock(finding, dialect.Emoji(ReportEmoji.Warning) + " ")),
            ];
            if (added.Length > MaxAddedSuppressions)
                blocks.Add($"… and {Number(added.Length - MaxAddedSuppressions)} more added in this change.");
            return blocks;
        }

        // ---- Sections (§5.3) ----

        public void Sections(Middle middle)
        {
            foreach (ReportSection section in ReportSections.Of(result))
            {
                int count = ReportSections.Count(section);
                (string title, ReportEmoji emoji, bool collapsed) = section.Kind switch
                {
                    ReportSectionKind.Blocking => ("Blocking", ReportEmoji.Fail, false),
                    ReportSectionKind.Warnings => ("Warnings", ReportEmoji.Warning, false),
                    ReportSectionKind.FailingTests => ("Failing tests", ReportEmoji.Fail, false),
                    ReportSectionKind.ExpectationsChanged => ("Expectations changed", ReportEmoji.Info, true),
                    _ => ("Info", ReportEmoji.Info, true),
                };
                string glyph = dialect.Emoji(emoji);

                middle.BeginSection(
                    $"#### {glyph} {title} ({Number(count)})",
                    collapsed ? dialect.DetailsOpen("Show " + Number(count)) : null);

                switch (section.Kind)
                {
                    case ReportSectionKind.FailingTests:
                        FailingTests(middle, section, glyph);
                        break;
                    case ReportSectionKind.ExpectationsChanged:
                        Expectations(middle, section, glyph);
                        break;
                    default:
                        RuleGroups(middle, section, glyph, section.Kind == ReportSectionKind.Info ? MaxInfo : int.MaxValue);
                        break;
                }

                middle.EndSection(dialect.DetailsClose());
            }
        }

        private void RuleGroups(Middle middle, ReportSection section, string glyph, int cap)
        {
            int shown = 0;
            foreach (RuleGroup group in section.Groups)
            {
                // TODO(spec 046): link the rule ID to RuleCatalog.HelpUri when the catalog has it (§5.3).
                middle.BeginGroup(dialect.Bold(MarkdownText.Escape(Cut(group.RuleId)) + " " + MarkdownText.Escape(Cut(group.Title))));
                foreach (ReportedFinding finding in group.Findings)
                {
                    if (shown == cap)
                        break;
                    middle.Finding(FindingBlock(finding, glyph), suppressed: false);
                    shown++;
                }
            }

            int total = section.Findings.Count();
            if (total > shown)
                middle.Cap($"… and {Number(total - shown)} more.", total - shown, suppressed: false);
        }

        private void FailingTests(Middle middle, ReportSection section, string glyph)
        {
            List<List<ReportedFinding>> tests = [];
            Dictionary<string, List<ReportedFinding>> byTest = new(StringComparer.Ordinal);
            foreach (ReportedFinding finding in section.Findings)
            {
                string key = finding.Subject is ReportedTestSubject test ? "test:" + test.Key : "finding:" + finding.Id;
                if (!byTest.TryGetValue(key, out List<ReportedFinding>? findings))
                {
                    findings = [];
                    byTest.Add(key, findings);
                    tests.Add(findings);
                }

                findings.Add(finding);
            }

            foreach (ReportedFinding finding in tests.Take(MaxFailingTests).SelectMany(test => test))
                middle.Finding(FindingBlock(finding, glyph), suppressed: false);

            if (tests.Count > MaxFailingTests)
            {
                int more = tests.Count - MaxFailingTests;
                middle.Cap(
                    $"… and {Plural(more, "more failing test")}. The job log lists them all.",
                    tests.Skip(MaxFailingTests).Sum(test => test.Count),
                    suppressed: false);
            }
        }

        private void Expectations(Middle middle, ReportSection section, string glyph)
        {
            List<(string? Class, List<ReportedFinding> Findings)> groups = [];
            List<ReportedFinding> other = [];
            foreach (ReportedFinding finding in section.Findings)
            {
                if (ClassUnderTest(finding) is not { } name)
                {
                    other.Add(finding);
                    continue;
                }

                int index = groups.FindIndex(group => string.Equals(group.Class, name, StringComparison.Ordinal));
                if (index < 0)
                    groups.Add((name, [finding]));
                else
                    groups[index].Findings.Add(finding);
            }

            if (other.Count > 0)
                groups.Add((null, other));

            int shown = 0;
            int notStarted = 0;
            foreach ((string? name, List<ReportedFinding> findings) in groups)
            {
                int room = MaxExpectations - shown;
                if (room == 0)
                {
                    notStarted += findings.Count;
                    continue;
                }

                // "Other tests" is no class: only the section cap applies to it.
                int take = Math.Min(findings.Count, name is null ? room : Math.Min(room, MaxExpectationsPerClass));
                string heading = name is null ? dialect.Bold("Other tests") : dialect.Bold(CodeOf(name));
                middle.BeginGroup($"{heading} ({Number(findings.Count)})");
                foreach (ReportedFinding finding in findings.Take(take))
                    middle.Finding(FindingBlock(finding, glyph), suppressed: false);
                shown += take;

                int rest = findings.Count - take;
                if (rest == 0)
                    continue;
                if (name is null)
                    notStarted += rest;
                else
                    middle.Cap($"… and {Number(rest)} more in {CodeOf(name)}.", rest, suppressed: false);
            }

            if (notStarted > 0)
                middle.Cap($"… and {Plural(notStarted, "more expectation change")}.", notStarted, suppressed: false);
        }

        // The class a finding's first evidence item that names one gives (Spec 085 §7.2).
        private static string? ClassUnderTest(ReportedFinding finding) =>
            finding.Evidence
                .Select(item => item.Data.TryGetValue(ClassUnderTestKey, out EvidenceValue? value) && value.Kind == EvidenceValueKind.Text ? value.TextValue : null)
                .FirstOrDefault(name => name is not null);

        // ---- Other suppressed (§5.5) ----

        public void OtherSuppressed(Middle middle)
        {
            ReportedFinding[] others = [.. result.Suppressed.Where(finding => !IsAdded(finding))];
            if (others.Length == 0)
                return;

            middle.BeginSection(
                $"#### {dialect.Emoji(ReportEmoji.Suppressed)} Suppressed ({Number(others.Length)})",
                dialect.DetailsOpen("Show " + Number(others.Length)));
            foreach (ReportedFinding finding in others.Take(MaxOtherSuppressed))
                // A fixed glyph leads the line: a rule ID from a forged file could otherwise start it
                // with four spaces and turn the block into an indented code block (§7).
                middle.Finding(SuppressedBlock(finding, dialect.Emoji(ReportEmoji.Suppressed) + " "), suppressed: true);
            if (others.Length > MaxOtherSuppressed)
                middle.Cap($"… and {Number(others.Length - MaxOtherSuppressed)} more.", others.Length - MaxOtherSuppressed, suppressed: true);
            middle.EndSection(dialect.DetailsClose());
        }

        // ---- Truncation note (§8.3) ----

        public string? NotShown(Middle middle)
        {
            int findings = result.Findings.Count - middle.ShownFindings - middle.AccountedFindings;
            int suppressed = result.Suppressed.Count(finding => !IsAdded(finding)) - middle.ShownSuppressed - middle.AccountedSuppressed;
            string?[] parts =
            [
                findings > 0 ? Plural(findings, "finding") : null,
                suppressed > 0 ? Plural(suppressed, "suppressed finding") : null,
            ];
            string missing = string.Join(" and ", parts.OfType<string>());
            string limit = medium == MarkdownMedium.Comment ? "comment" : "summary";
            return missing.Length == 0
                ? null
                : $"> Not shown here: {missing} ({limit} size limit). The job log and `--format json` have them all.";
        }

        // ---- Findings (§5.4) ----

        private string FindingBlock(ReportedFinding finding, string glyph)
        {
            List<string> blocks = [Lead(glyph, null, finding)];

            // Leading spaces go: four of them after "- " would make the item an indented code block
            // that shows the escaped text raw (§7).
            string[] evidence = [.. finding.Evidence.Select(item => item.Text.TrimStart(' ')).Where(text => text.Length > 0)];
            if (evidence.Length > 0)
            {
                List<string> items = [.. evidence.Take(MaxEvidence).Select(text => "- " + Sentence(text))];
                if (evidence.Length > MaxEvidence)
                    items.Add($"- … and {Number(evidence.Length - MaxEvidence)} more in the job log.");
                blocks.Add(string.Join('\n', items));
            }

            if (Hint(finding) is { } hint)
                blocks.Add(dialect.Small(hint));
            return string.Join("\n\n", blocks);
        }

        private string SuppressedBlock(ReportedFinding finding, string prefix)
        {
            string lead = Lead(prefix.TrimEnd(), MarkdownText.Escape(Cut(finding.RuleId)), finding);
            return finding.Suppression is { } suppression
                ? lead + dialect.LineBreak() + SuppressionLine(suppression)
                : lead;
        }

        // `<emoji> <ruleId> <subject> in <location><br>` then the message. Without a subject the line
        // starts with the location; with neither, the message goes on the first line.
        private string Lead(string glyph, string? ruleId, ReportedFinding finding)
        {
            List<string> head = [];
            if (glyph.Length > 0)
                head.Add(glyph);
            if (ruleId is not null)
                head.Add(ruleId);

            string? subject = finding.Subject switch
            {
                ReportedTestSubject test => CodeOf(test.Name),
                ReportedFileSubject file => CodeOf(file.Path),
                _ => null,
            };
            string? location = finding.Locations.Count > 0 ? Location(finding.Locations[0]) : null;

            bool named = subject is not null || location is not null;
            if (subject is not null)
                head.Add(subject);
            if (location is not null)
                head.Add(subject is null ? location : "in " + location);

            string message = Sentence(finding.Message);
            return named ? string.Join(' ', head) + dialect.LineBreak() + message : string.Join(' ', [.. head, message]);
        }

        private static string Location(FindingLocation location)
        {
            string path = Cut(location.Path);
            if (location.Span is { } span)
                path += ":" + Number(span.Line);

            string text = MarkdownText.Code(path);
            if (location.Side == LocationSide.Base)
                text += location.HeadPath is { } headPath ? $" (base, now {CodeOf(headPath)})" : " (base)";
            return text;
        }

        private static string SuppressionLine(ReportedSuppression suppression)
        {
            string at = MarkdownText.Code(Cut(suppression.File) + ":" + Number(suppression.Line));
            string where = suppression.Source switch
            {
                SuppressionSource.Inline => "inline at " + at,
                SuppressionSource.Config => "in " + at,
                _ => "at " + at,
            };

            // Whoever wrote the PR wrote the reason: a code span keeps it inert and whole.
            return $"Suppressed {where}: {CodeOf(suppression.Reason)}";
        }

        // Exact or absent (Spec 034 §4.3): a hint value over the cut would no longer be exact.
        private string? Hint(ReportedFinding finding)
        {
            if (!_hints || finding.Level is not (PolicyLevel.Warn or PolicyLevel.Block)
                || SuppressionHints.For(finding) is not { } hint)
            {
                return null;
            }

            string value = hint switch
            {
                ConfigTestHint test => test.Test,
                ConfigPathHint path => path.Path,
                _ => string.Empty,
            };
            return hint.RuleId.Length > MaxValueLength || value.Length > MaxValueLength ? null : ReportWords.Hint(hint);
        }

        private IEnumerable<Diagnostic> NoteDiagnostics() =>
            result.Diagnostics.Where(diagnostic => diagnostic.Severity is DiagnosticSeverity.Warning or DiagnosticSeverity.Error);

        private static string DiagnosticLocation(Diagnostic diagnostic)
        {
            if (diagnostic.File is null)
                return string.Empty;

            string location = Cut(diagnostic.File);
            if (diagnostic.Line is { } line)
            {
                location += ":" + Number(line);
                if (diagnostic.Column is { } column)
                    location += ":" + Number(column);
            }

            return MarkdownText.Code(location) + ": ";
        }

        private static bool IsAdded(ReportedFinding finding) => finding.Suppression?.AddedInChange == true;
    }
}
