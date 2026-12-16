// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Core.Runs;

/// <summary>
/// Turns sessions into one logical run per environment (Spec 023 §5). Pure: it reads only the
/// sessions, never changes them, and gives the same run for the same sessions in any input order.
/// </summary>
public static class RunAssembler
{
    private const int NamedTests = 5;

    /// <summary>Assembles the sessions of one run (Spec 023 §5).</summary>
    /// <param name="inputs">The sessions, in any order, with the files they came from.</param>
    /// <returns>The assembled run and its diagnostics (XPD038–XPD040), by environment.</returns>
    public static RunAssembly Assemble(IReadOnlyList<RunInput> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        Source[] sessions = [.. Distinct(inputs).Order(RunOrder.Instance)];
        for (int i = 0; i < sessions.Length; i++)
            sessions[i].Order = i;

        var diagnostics = new List<Diagnostic>();
        EnvironmentRun[] environments =
        [
            .. sessions
                .GroupBy(s => s.Session.Environment?.Key ?? string.Empty, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => Environment(g.Key, [.. g], diagnostics)),
        ];

        return new RunAssembly(new TestRun([.. sessions.Select(s => s.Session)], environments), diagnostics);
    }

    // §5.1 rule 1: one session per id, the smallest file kept, unless two runners sent one report.
    private static IEnumerable<Source> Distinct(IReadOnlyList<RunInput> inputs)
    {
        foreach (IGrouping<Guid, RunInput> group in inputs.GroupBy(i => i.Session.SessionId))
        {
            List<IGrouping<string, RunInput>> runners = [.. group
                .Where(i => RunnerName(i.Session) is not null)
                .GroupBy(i => RunnerName(i.Session)!, StringComparer.Ordinal)];

            if (runners.Count > 1)
            {
                foreach (IGrouping<string, RunInput> runner in runners)
                    yield return Smallest([.. runner]);
            }
            else
            {
                yield return Smallest([.. group]);
            }
        }
    }

    private static Source Smallest(IReadOnlyList<RunInput> copies)
    {
        RunInput kept = copies.Count == 1
            ? copies[0]
            : copies
                .OrderBy(c => c.File is null)
                .ThenBy(c => c.File, StringComparer.Ordinal)
                .ThenBy(c => SessionDocument.Write(c.Session), StringComparer.Ordinal)
                .First();
        return new Source(kept.Session, kept.File);
    }

    private static EnvironmentRun Environment(string key, IReadOnlyList<Source> sessions, List<Diagnostic> diagnostics)
    {
        foreach (Source partial in sessions.Where(s => s.Session.State == TestSessionState.Partial))
        {
            diagnostics.Add(DiagnosticCodes.Create(
                DiagnosticCodes.RunPartial,
                "The run stopped early (state: partial): tests it would have run after that are missing, not passed.",
                partial.File));
        }

        Item[] items =
        [
            .. sessions.SelectMany(s => s.Session.Executions.Select((e, i) => new Item(s, e, i))),
        ];

        var duplicates = new Duplicates();
        foreach (IGrouping<int?, Item> runAttempt in items.GroupBy(i => i.Source.Session.Run?.RunAttempt))
            RemoveDuplicates([.. runAttempt], duplicates);

        if (duplicates.Dropped > 0)
        {
            diagnostics.Add(DiagnosticCodes.Create(
                DiagnosticCodes.ResultsReportedTwice,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"{Count(duplicates.Dropped, "execution")} reported by more than one file {(duplicates.Dropped == 1 ? "was" : "were")} read once{In(key)}{FileList(duplicates.Files)}. Passing one format per run is enough.")));
        }

        var collisions = new List<(Item[] Attempts, SortedSet<string> Files)>();
        AssembledTest[] tests =
        [
            .. items
                .Where(i => !i.Dropped)
                .GroupBy(i => i, TestComparer.Instance)
                .Select(g => Test([.. g], collisions))
                .OrderBy(t => t.Key, StringComparer.Ordinal)
                .ThenBy(t => t.Target, StringComparer.Ordinal)
                .ThenBy(t => t.Assembly, StringComparer.OrdinalIgnoreCase),
        ];

        if (collisions.Count > 0)
            diagnostics.Add(Indistinct(key, collisions));

        return new EnvironmentRun(
            key,
            [.. sessions.Select(s => s.Session)],
            tests,
            sessions.Any(s => s.Session.State == TestSessionState.Partial));
    }

    // §5.3 pass 1 and §5.4, over one environment's executions of one run attempt.
    private static void RemoveDuplicates(Item[] items, Duplicates duplicates)
    {
        for (int i = 0; i < items.Length; i++)
            items[i].Group = i;

        foreach (IGrouping<Item, Item> family in items.GroupBy(i => i, FamilyComparer.Instance))
        {
            List<Item>[] cells =
            [
                .. family
                    .GroupBy(i => (i.Source, i.Execution.Target))
                    .Select(c => c.OrderBy(i => i, ProducerOrder.Instance).ToList()),
            ];

            for (int a = 0; a < cells.Length; a++)
            {
                for (int b = a + 1; b < cells.Length; b++)
                {
                    List<Item> left = cells[a];
                    List<Item> right = cells[b];
                    if (left[0].Source == right[0].Source || !Comparable(left[0].Execution.Target, right[0].Execution.Target))
                        continue;

                    foreach (Item x in left)
                    {
                        foreach (Item y in right.Where(y => SameSlot(x, y) && IsDuplicate(x, y)))
                            Link(x, y, items, duplicates);
                    }

                    // Writers that keep only the last attempt (§5.4): compared with the other's last, any slot.
                    if (left.Count == 1 && right.Count > 1 && IsTwoWritersDuplicate(left[0], right[^1]))
                        Link(left[0], right[^1], items, duplicates);
                    if (right.Count == 1 && left.Count > 1 && IsTwoWritersDuplicate(right[0], left[^1]))
                        Link(right[0], left[^1], items, duplicates);
                }
            }
        }

        foreach (IGrouping<int, Item> group in items.GroupBy(i => Root(items, i.Group)).Where(g => g.Count() > 1))
        {
            Item keeper = group
                .OrderBy(i => ProducerRank(i.Source.Session.Producer.Name))
                .ThenBy(i => i.Source.Order)
                .ThenBy(i => i.Index)
                .First();

            // One session's executions were resolved by its producer: they are never each other's duplicates.
            foreach (Item item in group.Where(i => i.Source != keeper.Source))
                duplicates.Drop(item);
        }
    }

    private static void Link(Item x, Item y, Item[] items, Duplicates duplicates)
    {
        duplicates.Involve(x);
        duplicates.Involve(y);

        if (string.Equals(x.Execution.Target, y.Execution.Target, StringComparison.Ordinal))
        {
            int rootX = Root(items, x.Group);
            int rootY = Root(items, y.Group);
            if (rootX != rootY)
                items[Math.Max(rootX, rootY)].Group = Math.Min(rootX, rootY);
            return;
        }

        // §5.2: a target-less report of a test with a target is dropped, never linked, so two targets
        // never meet in one group through it.
        duplicates.Drop(x.Execution.Target is null ? x : y);
    }

    private static int Root(Item[] items, int index)
    {
        while (items[index].Group != index)
            index = items[index].Group;
        return index;
    }

    private static AssembledTest Test(Item[] executions, List<(Item[] Attempts, SortedSet<string> Files)> collisions)
    {
        var indistinct = new HashSet<int?>();
        var shared = new HashSet<int?>();
        var collided = new SortedSet<string>(StringComparer.Ordinal);
        bool anyCollision = false;
        foreach (IGrouping<int?, Item> runAttempt in executions.GroupBy(i => i.Source.Session.Run?.RunAttempt))
        {
            Item[] attempts = [.. runAttempt];
            bool collision = false;
            for (int a = 0; a < attempts.Length; a++)
            {
                for (int b = a + 1; b < attempts.Length; b++)
                {
                    Item x = attempts[a];
                    Item y = attempts[b];

                    // One session, one slot: its producer demoted several cases to one key (Spec 002 §7).
                    if (x.Source == y.Source && SameSlot(x, y))
                        shared.Add(runAttempt.Key);

                    if (x.Source == y.Source || !SameSlot(x, y) || IsRerun(x, y))
                        continue;

                    collision = true;
                    AddFile(collided, x.Source.File);
                    AddFile(collided, y.Source.File);
                }
            }

            anyCollision |= collision;
            if (collision || attempts.Any(i => i.Execution.Identity.Indistinct == true))
                indistinct.Add(runAttempt.Key);
        }

        Item[] ordered = [.. executions.Order(AttemptOrder.Instance)];
        if (anyCollision)
            collisions.Add((ordered, collided));

        var attemptsOut = new AssembledAttempt[ordered.Length];
        int number = 0;
        for (int i = 0; i < ordered.Length; i++)
        {
            int? runAttempt = ordered[i].Source.Session.Run?.RunAttempt;
            number = i > 0 && ordered[i - 1].Source.Session.Run?.RunAttempt == runAttempt ? number + 1 : 1;
            attemptsOut[i] = new AssembledAttempt(ordered[i].Source.Session, ordered[i].Execution, number, indistinct.Contains(runAttempt), shared.Contains(runAttempt));
        }

        TestExecution first = ordered[0].Execution;
        return new AssembledTest(first.Identity.Key, first.Target, first.Identity.Assembly, attemptsOut);
    }

    private static Diagnostic Indistinct(string key, List<(Item[] Attempts, SortedSet<string> Files)> collisions)
    {
        IEnumerable<(Item[] Attempts, SortedSet<string> Files)> named = collisions
            .OrderBy(c => c.Attempts[0].Execution.Identity.Key, StringComparer.Ordinal)
            .ThenBy(c => c.Attempts[0].Execution.Target, StringComparer.Ordinal)
            .ThenBy(c => c.Attempts[0].Execution.Identity.Assembly, StringComparer.OrdinalIgnoreCase)
            .Take(NamedTests);

        var message = new StringBuilder();
        message.Append(CultureInfo.InvariantCulture, $"{Count(collisions.Count, "test")}{In(key)} {(collisions.Count == 1 ? "was" : "were")} reported by two files in the same attempt and may be two tests or two jobs, so {(collisions.Count == 1 ? "it keeps" : "they keep")} no history for this run: ");
        message.AppendJoin("; ", named.Select(c =>
        {
            TestExecution execution = c.Attempts[0].Execution;
            string target = execution.Target is null ? string.Empty : $" [{execution.Target}]";
            string files = c.Files.Count == 0 ? string.Empty : $" ({string.Join(", ", c.Files)})";
            return execution.Identity.Key + target + files;
        }));
        if (collisions.Count > NamedTests)
            message.Append("; …");
        message.Append(". For matrix legs, give each leg its own --env.");

        return DiagnosticCodes.Create(DiagnosticCodes.ResultsIndistinct, message.ToString());
    }

    // §5.4: duplicates.
    private static bool IsDuplicate(Item x, Item y)
    {
        if (OutcomeClass(x.Execution.Outcome) != OutcomeClass(y.Execution.Outcome) || TwoRunners(x.Source, y.Source))
            return false;

        if (!SameProducer(x, y))
            return !Disjoint(x.Source.Session, y.Source.Session);

        // One writer's report given twice: identical timing, and a test that two packages can't share.
        return x.Execution.Duration == y.Execution.Duration
            && x.Execution.StartedAt == y.Execution.StartedAt
            && (x.Execution.Identity.Assembly is not null || IsFingerprinted(x));
    }

    private static bool IsTwoWritersDuplicate(Item x, Item y) =>
        !SameProducer(x, y)
        && OutcomeClass(x.Execution.Outcome) == OutcomeClass(y.Execution.Outcome)
        && !TwoRunners(x.Source, y.Source)
        && !Disjoint(x.Source.Session, y.Source.Session);

    // §5.5: a rerun only on positive signs; anything else is a collision.
    private static bool IsRerun(Item x, Item y)
    {
        TestExecution execution = x.Execution;
        bool fingerprinted = IsFingerprinted(x);
        bool oneTest = execution.Target is not null
            ? execution.Identity.Assembly is not null || fingerprinted
            : execution.Identity.Assembly is null && fingerprinted;

        return oneTest
            && !TwoRunners(x.Source, y.Source)
            && Known(x.Source.Session) && Known(y.Source.Session)
            && Disjoint(x.Source.Session, y.Source.Session);
    }

    private static bool IsFingerprinted(Item item) => item.Execution.Identity.KeyKind == IdentityKeyKind.Fingerprint;

    private static bool SameProducer(Item x, Item y) =>
        string.Equals(x.Source.Session.Producer.Name, y.Source.Session.Producer.Name, StringComparison.Ordinal);

    private static bool SameSlot(Item x, Item y) =>
        x.Execution.Attempt.Origin == y.Execution.Attempt.Origin && x.Execution.Attempt.Number == y.Execution.Attempt.Number;

    private static bool Comparable(string? a, string? b) =>
        string.Equals(a, b, StringComparison.Ordinal) || a is null || b is null;

    private static bool TwoRunners(Source a, Source b) =>
        RunnerName(a.Session) is { } x && RunnerName(b.Session) is { } y && !string.Equals(x, y, StringComparison.Ordinal);

    private static string? RunnerName(TestSession session) => session.Environment?.Runner?.Name;

    private static bool Known(TestSession session) => session.StartedAt is not null && session.EndedAt is not null;

    // Both time ranges known and apart. Ranges that touch overlap: one after the other must be proven.
    private static bool Disjoint(TestSession a, TestSession b) =>
        Known(a) && Known(b)
        && (Utc(a.EndedAt!.Value) < Utc(b.StartedAt!.Value) || Utc(b.EndedAt!.Value) < Utc(a.StartedAt!.Value));

    private static int OutcomeClass(TestOutcome outcome) => outcome switch
    {
        TestOutcome.Passed => 0,
        TestOutcome.Failed or TestOutcome.Timeout => 1,
        _ => 2,
    };

    private static int ProducerRank(string producer) => producer switch
    {
        SessionProducer.ImportTrx => 1,
        SessionProducer.ImportJunit => 2,
        _ => 0,
    };

    private static DateTime Utc(DateTime value) =>
        value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : DateTime.SpecifyKind(value, DateTimeKind.Utc);

    private static void AddFile(SortedSet<string> files, string? file)
    {
        if (file is not null)
            files.Add(file);
    }

    private static string Count(int count, string noun) =>
        string.Create(CultureInfo.InvariantCulture, $"{count} {noun}{(count == 1 ? string.Empty : "s")}");

    private static string In(string key) => key.Length == 0 ? string.Empty : $" in environment {key}";

    private static string FileList(SortedSet<string> files) => files.Count == 0 ? string.Empty : ": " + string.Join(", ", files);

    /// <summary>A distinct session with the file it was kept from and its place in run order.</summary>
    private sealed class Source(TestSession session, string? file)
    {
        public TestSession Session { get; } = session;

        public string? File { get; } = file;

        public int Order { get; set; }
    }

    private sealed class Item(Source source, TestExecution execution, int index)
    {
        public Source Source { get; } = source;

        public TestExecution Execution { get; } = execution;

        public int Index { get; } = index;

        public bool Dropped { get; set; }

        // Union-find parent within one run attempt's duplicate pass.
        public int Group { get; set; }
    }

    private sealed class Duplicates
    {
        public int Dropped { get; private set; }

        public SortedSet<string> Files { get; } = new(StringComparer.Ordinal);

        public void Involve(Item item) => AddFile(Files, item.Source.File);

        public void Drop(Item item)
        {
            if (item.Dropped)
                return;
            item.Dropped = true;
            Dropped++;
        }
    }

    // §5.1 rule 2. Ties past the session id only when one id sits on two runners.
    private sealed class RunOrder : IComparer<Source>
    {
        public static readonly RunOrder Instance = new();

        public int Compare(Source? x, Source? y)
        {
            if (ReferenceEquals(x, y))
                return 0;
            ArgumentNullException.ThrowIfNull(x);
            ArgumentNullException.ThrowIfNull(y);

            int order = Nullable.Compare(x.Session.Run?.RunAttempt, y.Session.Run?.RunAttempt);
            if (order != 0)
                return order;

            DateTime? xStart = Start(x.Session);
            DateTime? yStart = Start(y.Session);
            if (xStart.HasValue != yStart.HasValue)
                return xStart.HasValue ? -1 : 1;
            order = Nullable.Compare(xStart, yStart);
            if (order != 0)
                return order;

            order = string.CompareOrdinal(x.Session.SessionId.ToString("D"), y.Session.SessionId.ToString("D"));
            if (order != 0)
                return order;

            order = string.CompareOrdinal(RunnerName(x.Session), RunnerName(y.Session));
            return order != 0
                ? order
                : string.CompareOrdinal(SessionDocument.Write(x.Session), SessionDocument.Write(y.Session));
        }

        private static DateTime? Start(TestSession session) =>
            session.StartedAt is { } start ? Utc(start) : session.EndedAt is { } end ? Utc(end) : null;
    }

    // The producer's own order within one session (§5.6 step 3).
    private sealed class ProducerOrder : IComparer<Item>
    {
        public static readonly ProducerOrder Instance = new();

        public int Compare(Item? x, Item? y)
        {
            ArgumentNullException.ThrowIfNull(x);
            ArgumentNullException.ThrowIfNull(y);
            int order = x.Execution.Attempt.Origin.CompareTo(y.Execution.Attempt.Origin);
            if (order == 0)
                order = x.Execution.Attempt.Number.CompareTo(y.Execution.Attempt.Number);
            return order != 0 ? order : x.Index.CompareTo(y.Index);
        }
    }

    // §5.6: run attempt, session run order, then the producer's order.
    private sealed class AttemptOrder : IComparer<Item>
    {
        public static readonly AttemptOrder Instance = new();

        public int Compare(Item? x, Item? y)
        {
            ArgumentNullException.ThrowIfNull(x);
            ArgumentNullException.ThrowIfNull(y);
            int order = Nullable.Compare(x.Source.Session.Run?.RunAttempt, y.Source.Session.Run?.RunAttempt);
            if (order == 0)
                order = x.Source.Order.CompareTo(y.Source.Order);
            return order != 0 ? order : ProducerOrder.Instance.Compare(x, y);
        }
    }

    // A test (§2): key and target ordinal, assembly ignoring case.
    private sealed class TestComparer : IEqualityComparer<Item>
    {
        public static readonly TestComparer Instance = new();

        public bool Equals(Item? x, Item? y) =>
            FamilyComparer.Instance.Equals(x, y)
            && string.Equals(x!.Execution.Target, y!.Execution.Target, StringComparison.Ordinal);

        public int GetHashCode(Item obj) =>
            HashCode.Combine(FamilyComparer.Instance.GetHashCode(obj), obj.Execution.Target is { } t ? StringComparer.Ordinal.GetHashCode(t) : 0);
    }

    // The tests a duplicate may join across a missing target (§5.2): key and assembly.
    private sealed class FamilyComparer : IEqualityComparer<Item>
    {
        public static readonly FamilyComparer Instance = new();

        public bool Equals(Item? x, Item? y) =>
            ReferenceEquals(x, y)
            || (x is not null && y is not null
                && string.Equals(x.Execution.Identity.Key, y.Execution.Identity.Key, StringComparison.Ordinal)
                && string.Equals(x.Execution.Identity.Assembly, y.Execution.Identity.Assembly, StringComparison.OrdinalIgnoreCase));

        public int GetHashCode(Item obj)
        {
            ArgumentNullException.ThrowIfNull(obj);
            string? assembly = obj.Execution.Identity.Assembly;
            return HashCode.Combine(
                StringComparer.Ordinal.GetHashCode(obj.Execution.Identity.Key),
                assembly is null ? 0 : StringComparer.OrdinalIgnoreCase.GetHashCode(assembly));
        }
    }
}
