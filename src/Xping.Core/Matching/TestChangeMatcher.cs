// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Matching;

/// <summary>
/// Says which old test became which new one (Spec 017): pairs by fingerprint, name and body, finds
/// splits and merges, and gives each test its <see cref="TestChange"/>.
/// </summary>
public static class TestChangeMatcher
{
    /// <summary>
    /// Matches the tests of a change set. Pure and deterministic: no IO, no clock. The result
    /// doesn't depend on the order of the files or tests.
    /// </summary>
    /// <param name="facts">The facts of every changed test file.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <returns>The changes, the scored candidates and XPD028 for a language over the cap.</returns>
    public static TestMatch Match(ChangeSetFacts facts, CancellationToken cancellationToken) =>
        Match(facts, Thresholds.MaxCandidatePairs, cancellationToken);

    /// <summary>As <see cref="Match(ChangeSetFacts, CancellationToken)"/>, with the cap given, so tests can lower it.</summary>
    internal static TestMatch Match(ChangeSetFacts facts, long maxCandidatePairs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        ArgumentOutOfRangeException.ThrowIfNegative(maxCandidatePairs);

        FileFacts[] files =
        [
            .. facts.Files
                .OrderBy(f => f.Path, StringComparer.Ordinal)
                .ThenBy(f => f.OldPath, StringComparer.Ordinal)
                .ThenBy(f => f.Language, StringComparer.Ordinal),
        ];

        List<TestChange> changes = [];
        List<PairingCandidate> candidates = [];
        List<Diagnostic> diagnostics = [];

        IEnumerable<IGrouping<string, int>> languages = Enumerable.Range(0, files.Length)
            .GroupBy(i => files[i].Language, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (IGrouping<string, int> language in languages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LanguageMatch match = new(language.Key, [.. language.Select(i => (files[i], i))], maxCandidatePairs, cancellationToken);
            match.Run(changes, candidates, diagnostics);
        }

        changes.Sort(CompareChanges);
        candidates.Sort(CompareCandidates);
        return new TestMatch(changes, candidates, diagnostics);
    }

    /// <summary>
    /// Path, span start, span end, side (base first), then name: the order of Spec 017 §7. The name
    /// only breaks ties between declarations at one span, so the order never depends on input order.
    /// </summary>
    internal static int CompareVersions(TestVersion left, TestVersion right)
    {
        int order = string.CompareOrdinal(left.Path, right.Path);
        if (order == 0)
            order = Span.Compare(left.Test.Span, right.Test.Span);
        if (order == 0)
            order = SideRank(left.Side).CompareTo(SideRank(right.Side));
        if (order == 0)
            order = string.CompareOrdinal(left.Test.Name, right.Test.Name);
        return order;
    }

    private static int SideRank(LocationSide side) => side == LocationSide.Base ? 0 : 1;

    private static int CompareChanges(TestChange left, TestChange right)
    {
        int order = CompareVersions(left.Subject, right.Subject);
        if (order == 0)
            order = (left.Old is null ? 0 : 1).CompareTo(right.Old is null ? 0 : 1);
        if (order == 0 && left.Old is not null && right.Old is not null)
            order = CompareVersions(left.Old, right.Old);
        return order;
    }

    private static int CompareCandidates(PairingCandidate left, PairingCandidate right)
    {
        int order = CompareVersions(left.Old, right.Old);
        if (order == 0)
            order = CompareVersions(left.New, right.New);
        if (order == 0)
            order = left.Measure.CompareTo(right.Measure);
        return order;
    }

    /// <summary>The thresholds of Spec 017 §2: code constants, not configuration (Q11, Spec 005).</summary>
    internal static class Thresholds
    {
        /// <summary>The Dice score of a body pair; containment and coverage for split and merge.</summary>
        public static Fraction PairScore { get; } = new(4, 5);

        /// <summary>The margin over the runner-up.</summary>
        public static Fraction Lead { get; } = new(1, 10);

        /// <summary>Scored candidate pairs per language (§8).</summary>
        public const long MaxCandidatePairs = 1_000_000;
    }

    /// <summary>One test on one side, with what the matcher learns about it.</summary>
    private sealed class Node
    {
        public Node(TestVersion version, int file, int index, int[] shingles)
        {
            Version = version;
            File = file;
            Index = index;
            Shingles = shingles;
        }

        public TestVersion Version { get; }

        public TestFacts Test => Version.Test;

        /// <summary>The file pair it came from: same value, same file (§2).</summary>
        public int File { get; }

        /// <summary>Its position in its side's list.</summary>
        public int Index { get; }

        /// <summary>The ids of its shingles, distinct and sorted.</summary>
        public int[] Shingles { get; }

        public bool Live => Test.Disabled is null;

        public Node? Pair { get; set; }

        public TestPairing PairedBy { get; set; }

        public Fraction PairScore { get; set; }

        /// <summary>In the body pool (§4.3): left unpaired by fingerprint and name.</summary>
        public bool InPool { get; set; }

        /// <summary>Shared shingle counts with the other side's tests, by index; for pool tests only.</summary>
        public Dictionary<int, int>? Shared { get; set; }

        public Top Best { get; } = new();

        public List<Node> AmbiguousWith { get; } = [];

        public bool Ambiguous => AmbiguousWith.Count > 0;

        /// <summary>For an old test: it is the old test of a split.</summary>
        public bool SplitOld { get; set; }

        /// <summary>For a new test: it is the successor or a part of a split.</summary>
        public bool InSplit { get; set; }

        /// <summary>For a new test: it is the new test of a merge.</summary>
        public bool MergeNew { get; set; }

        /// <summary>For a split part, its old test; for a merge source, its new test.</summary>
        public Node? PieceOf { get; set; }

        public Fraction PieceScore { get; set; }

        public bool IsPrimaryPiece { get; set; } = true;
    }

    /// <summary>The best score of a test against the other side, and the best of the rest.</summary>
    private sealed class Top
    {
        private int _firstIndex = -1;

        public Fraction First { get; private set; }

        public Fraction Second { get; private set; }

        public void Offer(Fraction score, int index)
        {
            if (_firstIndex < 0 || score > First)
            {
                if (_firstIndex >= 0)
                    Second = First;
                First = score;
                _firstIndex = index;
            }
            else if (score > Second)
            {
                Second = score;
            }
        }

        /// <summary>The best score against any test but <paramref name="index"/>; 0 when there is none.</summary>
        public Fraction Excluding(int index) => index == _firstIndex ? Second : First;
    }

    private sealed class LanguageMatch
    {
        private readonly string _language;
        private readonly (FileFacts File, int Index)[] _files;
        private readonly long _cap;
        private readonly CancellationToken _cancellationToken;
        private readonly List<Node> _old = [];
        private readonly List<Node> _new = [];
        private readonly Dictionary<string, int> _shingleIds = new(StringComparer.Ordinal);
        private readonly List<PairingCandidate> _candidates = [];
        private bool _headNotAnalyzed;
        private bool _baseNotAnalyzed;

        public LanguageMatch(string language, (FileFacts File, int Index)[] files, long cap, CancellationToken cancellationToken)
        {
            _language = language;
            _files = files;
            _cap = cap;
            _cancellationToken = cancellationToken;
        }

        private bool AnyNotAnalyzed => _headNotAnalyzed || _baseNotAnalyzed;

        public void Run(List<TestChange> changes, List<PairingCandidate> candidates, List<Diagnostic> diagnostics)
        {
            Load();
            PairByFingerprint();
            PairByName();
            PairByMemberName();

            // §3 rule 4: a counterpart may sit in the unanalyzed file, where it can't compete.
            if (!AnyNotAnalyzed)
            {
                if (!CountAndScore())
                {
                    diagnostics.Add(CapDiagnostic());
                    return;
                }

                PairByBody();
                Split();
                Merge();
            }

            Emit(changes);
            candidates.AddRange(_candidates);
        }

        // §3: unanalyzed files give no tests, and set the guard for the language.
        private void Load()
        {
            foreach ((FileFacts file, int index) in _files)
            {
                FactsSide? oldSide = file.Status == FileChangeStatus.Added ? null : file.Old;
                FactsSide? newSide = file.Status == FileChangeStatus.Deleted ? null : file.New;
                bool oldUnanalyzed = oldSide?.Analysis == SideAnalysis.NotAnalyzed;
                bool newUnanalyzed = newSide?.Analysis == SideAnalysis.NotAnalyzed;
                _baseNotAnalyzed |= oldUnanalyzed;
                _headNotAnalyzed |= newUnanalyzed;
                if (oldUnanalyzed || newUnanalyzed)
                    continue;

                if (oldSide is not null)
                    Add(_old, file, index, LocationSide.Base, oldSide);
                if (newSide is not null)
                    Add(_new, file, index, LocationSide.Head, newSide);
            }
        }

        private void Add(List<Node> nodes, FileFacts file, int fileIndex, LocationSide side, FactsSide facts)
        {
            IEnumerable<TestFacts> tests = facts.Tests
                .OrderBy(t => t.Span, Comparer<Span>.Create(Span.Compare))
                .ThenBy(t => t.Name, StringComparer.Ordinal);
            foreach (TestFacts test in tests)
            {
                TestVersion version = new(file, side, test);
                nodes.Add(new Node(version, fileIndex, nodes.Count, ShingleIds(test)));
            }
        }

        private int[] ShingleIds(TestFacts test)
        {
            if (test.Body is not { Tokens.Count: > 0 } body)
                return [];

            // Interned by text, so two shingles are one id exactly when their text is equal (§8).
            HashSet<string> shingles = BodySimilarity.Shingles(body.Tokens);
            int[] ids = new int[shingles.Count];
            int i = 0;
            foreach (string shingle in shingles)
            {
                ref int id = ref CollectionsMarshal.GetValueRefOrAddDefault(_shingleIds, shingle, out bool exists);
                if (!exists)
                    id = _shingleIds.Count - 1;
                ids[i++] = id;
            }

            Array.Sort(ids);
            return ids;
        }

        private static void Link(Node old, Node @new, TestPairing how, Fraction score = default)
        {
            old.Pair = @new;
            @new.Pair = old;
            old.PairedBy = how;
            @new.PairedBy = how;
            old.PairScore = score;
            @new.PairScore = score;
        }

        // §4.1: exactly one unpaired test on each side with the fingerprint.
        private void PairByFingerprint()
        {
            Dictionary<string, List<Node>> news = Group(_new.Where(n => n.Test.Fingerprint is not null), n => n.Test.Fingerprint!);
            foreach ((string fingerprint, List<Node> olds) in Group(_old.Where(o => o.Test.Fingerprint is not null), o => o.Test.Fingerprint!))
            {
                if (olds.Count == 1 && news.TryGetValue(fingerprint, out List<Node>? candidates) && candidates.Count == 1)
                    Link(olds[0], candidates[0], TestPairing.Fingerprint);
            }
        }

        // §4.2 steps 1–3, name by name.
        private void PairByName()
        {
            Dictionary<string, List<Node>> news = Group(_new.Where(n => n.Pair is null), n => n.Test.Name);
            foreach ((string name, List<Node> olds) in Group(_old.Where(o => o.Pair is null), o => o.Test.Name))
            {
                if (!news.TryGetValue(name, out List<Node>? sameName))
                    continue;

                // Step 1: one each in a file.
                foreach (int file in olds.Select(o => o.File).Distinct())
                {
                    Node[] oldHere = [.. olds.Where(o => o.File == file)];
                    Node[] newHere = [.. sameName.Where(n => n.File == file)];
                    if (oldHere.Length == 1 && newHere.Length == 1)
                        Link(oldHere[0], newHere[0], TestPairing.Name);
                }

                // Step 2: one each left.
                Node[] oldLeft = [.. olds.Where(o => o.Pair is null)];
                Node[] newLeft = [.. sameName.Where(n => n.Pair is null)];
                if (oldLeft.Length == 1 && newLeft.Length == 1)
                {
                    Link(oldLeft[0], newLeft[0], TestPairing.Name);
                    continue;
                }

                // Step 3: equal bodies, in path then span order on each side. Sorted here because the
                // node lists follow the head path, and a base test's path is the old path of a renamed file.
                Dictionary<string, List<Node>> newByHash = Group(newLeft.Where(n => n.Test.Body is not null), n => n.Test.Body!.Hash);
                foreach ((string hash, List<Node> oldSame) in Group(oldLeft.Where(o => o.Test.Body is not null), o => o.Test.Body!.Hash))
                {
                    if (!newByHash.TryGetValue(hash, out List<Node>? newSame))
                        continue;
                    oldSame.Sort((left, right) => CompareVersions(left.Version, right.Version));
                    newSame.Sort((left, right) => CompareVersions(left.Version, right.Version));
                    for (int i = 0; i < Math.Min(oldSame.Count, newSame.Count); i++)
                        Link(oldSame[i], newSame[i], TestPairing.Name);
                }
            }
        }

        // §4.2 step 4: a class or namespace rename. Only C# defines a member name.
        private void PairByMemberName()
        {
            if (!string.Equals(_language, "csharp", StringComparison.Ordinal))
                return;

            Dictionary<string, List<Node>> news = Group(_new.Where(n => n.Pair is null), MemberKey);
            foreach ((string key, List<Node> olds) in Group(_old.Where(o => o.Pair is null), MemberKey))
            {
                if (olds.Count != 1 || !news.TryGetValue(key, out List<Node>? candidates) || candidates.Count != 1)
                    continue;

                Node old = olds[0];
                Node @new = candidates[0];
                Fraction score = BodySimilarity.Dice(Intersect(old.Shingles, @new.Shingles), old.Shingles.Length, @new.Shingles.Length);
                if (score >= Thresholds.PairScore)
                    Link(old, @new, TestPairing.Name);
            }
        }

        private static string MemberKey(Node node)
        {
            string name = node.Test.Name;
            return node.File.ToString(CultureInfo.InvariantCulture) + "\n" + name[(name.LastIndexOf('.') + 1)..];
        }

        /// <summary>
        /// §8: counts the candidate pairs of (pool old × every new) ∪ (every old × pool new) while
        /// it gathers their shared shingle counts. False as soon as the count passes the cap.
        /// </summary>
        private bool CountAndScore()
        {
            foreach (Node node in _old.Concat(_new))
                node.InPool = node.Pair is null;

            List<int>[] oldPostings = Postings(_old);
            List<int>[] newPostings = Postings(_new);
            long count = 0;

            foreach (Node old in _old.Where(o => o.InPool))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                old.Shared = [];
                foreach (int shingle in old.Shingles)
                {
                    foreach (int index in newPostings[shingle])
                    {
                        ref int shared = ref CollectionsMarshal.GetValueRefOrAddDefault(old.Shared, index, out bool seen);
                        shared++;
                        if (!seen && ++count > _cap)
                            return false;
                    }
                }
            }

            foreach (Node @new in _new.Where(n => n.InPool))
            {
                _cancellationToken.ThrowIfCancellationRequested();
                @new.Shared = [];
                foreach (int shingle in @new.Shingles)
                {
                    foreach (int index in oldPostings[shingle])
                    {
                        ref int shared = ref CollectionsMarshal.GetValueRefOrAddDefault(@new.Shared, index, out bool seen);
                        shared++;

                        // A pool old test's pairs were counted from its side.
                        if (!seen && !_old[index].InPool && ++count > _cap)
                            return false;
                    }
                }
            }

            return true;
        }

        private List<int>[] Postings(List<Node> nodes)
        {
            List<int>[] postings = new List<int>[_shingleIds.Count];
            for (int i = 0; i < postings.Length; i++)
                postings[i] = [];
            foreach (Node node in nodes)
            {
                foreach (int shingle in node.Shingles)
                    postings[shingle].Add(node.Index);
            }

            return postings;
        }

        private Diagnostic CapDiagnostic()
        {
            int poolOld = _old.Count(o => o.InPool);
            int poolNew = _new.Count(n => n.InPool);
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"The {_language} tests have more than {_cap} candidate pairs to score: {poolOld} old and {poolNew} new tests left to pair by body, of {_old.Count} old and {_new.Count} new. Its tests get no changes, so no diff rule reports on them.");
            return DiagnosticCodes.Create(DiagnosticCodes.TestPairingLimited, message);
        }

        private static Fraction Dice(Node old, Node @new, int shared) =>
            BodySimilarity.Dice(shared, old.Shingles.Length, @new.Shingles.Length);

        // §4.3: one pass. Every pool pair is judged against runner-ups from the whole language.
        private void PairByBody()
        {
            Node[] poolOld = [.. _old.Where(o => o.InPool)];
            Node[] poolNew = [.. _new.Where(n => n.InPool)];

            foreach (Node old in poolOld)
            {
                foreach ((int index, int shared) in old.Shared!)
                    old.Best.Offer(Dice(old, _new[index], shared), index);
            }

            foreach (Node @new in poolNew)
            {
                foreach ((int index, int shared) in @new.Shared!)
                    @new.Best.Offer(Dice(_old[index], @new, shared), index);
            }

            List<(Node Old, Node New, Fraction Score)> pairs = [];
            foreach (Node old in poolOld)
            {
                foreach ((int index, int shared) in old.Shared!)
                {
                    Node @new = _new[index];
                    if (!@new.InPool)
                        continue;

                    Fraction score = Dice(old, @new, shared);
                    switch (Judge(old, @new, score).Outcome)
                    {
                        case CandidateOutcome.Paired:
                            pairs.Add((old, @new, score));
                            break;
                        case CandidateOutcome.Ambiguous:
                            old.AmbiguousWith.Add(@new);
                            @new.AmbiguousWith.Add(old);
                            break;
                    }
                }
            }

            foreach ((Node old, Node @new, Fraction score) in pairs)
                Link(old, @new, TestPairing.Body, score);

            // §7: each pool test's best candidate among the pool, listed once.
            HashSet<(int, int)> listed = [];
            foreach (Node old in poolOld)
            {
                if (BestInPool(old, _new) is { } best)
                    ListDice(old, best, listed);
            }

            foreach (Node @new in poolNew)
            {
                if (BestInPool(@new, _old) is { } best)
                    ListDice(best, @new, listed);
            }
        }

        private static (CandidateOutcome Outcome, Fraction RunnerUp) Judge(Node old, Node @new, Fraction score)
        {
            Fraction other = old.Best.Excluding(@new.Index);
            Fraction mine = @new.Best.Excluding(old.Index);
            Fraction runnerUp = other > mine ? other : mine;

            CandidateOutcome outcome =
                score < Thresholds.PairScore ? CandidateOutcome.BelowThreshold
                : score < runnerUp ? CandidateOutcome.Outscored
                : !score.LeadsBy(runnerUp, Thresholds.Lead) ? CandidateOutcome.Ambiguous
                : CandidateOutcome.Paired;
            return (outcome, runnerUp);
        }

        private static Node? BestInPool(Node node, List<Node> others)
        {
            Node? best = null;
            Fraction bestScore = Fraction.Zero;
            foreach ((int index, int shared) in node.Shared!)
            {
                Node other = others[index];
                if (!other.InPool || shared == 0)
                    continue;

                Fraction score = node.Version.Side == LocationSide.Base ? Dice(node, other, shared) : Dice(other, node, shared);
                if (best is null || score > bestScore || (score == bestScore && CompareVersions(other.Version, best.Version) < 0))
                {
                    best = other;
                    bestScore = score;
                }
            }

            return best;
        }

        private void ListDice(Node old, Node @new, HashSet<(int, int)> listed)
        {
            if (!listed.Add((old.Index, @new.Index)))
                return;

            Fraction score = Dice(old, @new, old.Shared!.GetValueOrDefault(@new.Index));
            (CandidateOutcome outcome, Fraction runnerUp) = Judge(old, @new, score);
            _candidates.Add(new PairingCandidate(old.Version, @new.Version, PairingMeasure.Dice, score.Value, runnerUp.Value, outcome));
        }

        // A test with an ambiguous candidate or a disabled one is left out of split and merge (§5).
        private static bool Piece(Node node) => node.Live && !node.Ambiguous;

        // §5.1.
        private void Split()
        {
            List<(Node Part, Node Old, Fraction Score, Fraction RunnerUp, bool Qualifies)> tentative = [];
            foreach (Node @new in _new.Where(n => n.Pair is null && Piece(n)))
            {
                // A split's old test needs a live successor, if it has one: a disabled piece would hide the group.
                if (BestContainment(@new, _old, o => Piece(o) && (o.Pair is null || o.Pair.Live)) is not { } best)
                    continue;

                bool qualifies = best.Score >= Thresholds.PairScore && best.Score.LeadsBy(best.RunnerUp, Thresholds.Lead);
                tentative.Add((@new, best.Node, best.Score, best.RunnerUp, qualifies));
            }

            HashSet<Node> made = [];
            foreach (IGrouping<Node, (Node Part, Node Old, Fraction Score, Fraction RunnerUp, bool Qualifies)> group in
                tentative.Where(t => t.Qualifies).GroupBy(t => t.Old))
            {
                Node old = group.Key;
                Node? successor = old.Pair;
                Node[] parts = [.. group.Select(t => t.Part)];

                bool lostContent = successor is null || Coverage(old, [successor]) < Thresholds.PairScore;
                bool twoPieces = successor is not null || parts.Length >= 2;
                if (!lostContent || !twoPieces || Coverage(old, successor is null ? parts : [successor, .. parts]) < Thresholds.PairScore)
                    continue;

                old.SplitOld = true;
                if (successor is not null)
                    successor.InSplit = true;

                Node? first = successor is null ? parts.MinBy(p => p.Version, Comparer<TestVersion>.Create(CompareVersions)) : null;
                foreach ((Node part, _, Fraction score, _, _) in group)
                {
                    part.InSplit = true;
                    part.PieceOf = old;
                    part.PieceScore = score;
                    part.IsPrimaryPiece = part == first;
                    made.Add(part);
                }
            }

            foreach ((Node part, Node old, Fraction score, Fraction runnerUp, _) in tentative)
            {
                CandidateOutcome outcome = made.Contains(part) ? CandidateOutcome.Split : CandidateOutcome.Rejected;
                _candidates.Add(new PairingCandidate(old.Version, part.Version, PairingMeasure.Containment, score.Value, runnerUp.Value, outcome));
            }
        }

        // §5.2.
        private void Merge()
        {
            List<(Node Source, Node New, Fraction Score, Fraction RunnerUp, bool Qualifies)> tentative = [];
            foreach (Node old in _old.Where(o => o.Pair is null && Piece(o) && !o.SplitOld))
            {
                if (BestContainment(old, _new, n => Piece(n) && !n.InSplit && (n.Pair is null || n.Pair.Live)) is not { } best)
                    continue;

                bool qualifies = best.Score >= Thresholds.PairScore && best.Score.LeadsBy(best.RunnerUp, Thresholds.Lead);
                tentative.Add((old, best.Node, best.Score, best.RunnerUp, qualifies));
            }

            HashSet<Node> made = [];
            foreach (IGrouping<Node, (Node Source, Node New, Fraction Score, Fraction RunnerUp, bool Qualifies)> group in
                tentative.Where(t => t.Qualifies).GroupBy(t => t.New))
            {
                Node @new = group.Key;
                Node? predecessor = @new.Pair;
                Node[] sources = [.. group.Select(t => t.Source)];

                bool gainedContent = predecessor is null || Coverage(@new, [predecessor]) < Thresholds.PairScore;
                bool twoPieces = predecessor is not null || sources.Length >= 2;
                if (!gainedContent || !twoPieces || Coverage(@new, predecessor is null ? sources : [predecessor, .. sources]) < Thresholds.PairScore)
                    continue;

                @new.MergeNew = true;
                foreach ((Node source, _, Fraction score, _, _) in group)
                {
                    source.PieceOf = @new;
                    source.PieceScore = score;
                    made.Add(source);
                }
            }

            foreach ((Node source, Node @new, Fraction score, Fraction runnerUp, _) in tentative)
            {
                CandidateOutcome outcome = made.Contains(source) ? CandidateOutcome.Merged : CandidateOutcome.Rejected;
                _candidates.Add(new PairingCandidate(source.Version, @new.Version, PairingMeasure.Containment, score.Value, runnerUp.Value, outcome));
            }
        }

        /// <summary>
        /// The eligible test of <paramref name="others"/> that holds most of <paramref name="node"/>
        /// (ties by path and span), and the best containment of <paramref name="node"/> in any other
        /// test of the language, eligible or not (§5 rule 2).
        /// </summary>
        private static (Node Node, Fraction Score, Fraction RunnerUp)? BestContainment(Node node, List<Node> others, Func<Node, bool> eligible)
        {
            if (node.Shingles.Length == 0)
                return null;

            Node? best = null;
            int bestShared = 0;
            foreach ((int index, int shared) in node.Shared!)
            {
                Node other = others[index];
                if (shared == 0 || !eligible(other))
                    continue;
                if (best is null || shared > bestShared || (shared == bestShared && CompareVersions(other.Version, best.Version) < 0))
                {
                    best = other;
                    bestShared = shared;
                }
            }

            if (best is null)
                return null;

            int runnerUp = 0;
            foreach ((int index, int shared) in node.Shared!)
            {
                if (index != best.Index && shared > runnerUp)
                    runnerUp = shared;
            }

            return (best, BodySimilarity.Part(bestShared, node.Shingles.Length), BodySimilarity.Part(runnerUp, node.Shingles.Length));
        }

        private static Fraction Coverage(Node node, IEnumerable<Node> pieces)
        {
            HashSet<int> union = [];
            foreach (Node piece in pieces)
                union.UnionWith(piece.Shingles);
            return BodySimilarity.Part(node.Shingles.Count(union.Contains), node.Shingles.Length);
        }

        // §6.
        private void Emit(List<TestChange> changes)
        {
            foreach (Node old in _old)
            {
                if (old.Pair is { } @new)
                {
                    TestChangeKind kind = old.SplitOld ? TestChangeKind.Split
                        : @new.MergeNew ? TestChangeKind.Merged
                        : KindOf(old, @new);
                    double? score = old.PairedBy == TestPairing.Body ? old.PairScore.Value : null;
                    changes.Add(new TestChange(kind, old.Version, @new.Version, old.PairedBy, score));
                }
                else if (old.PieceOf is { } merged)
                {
                    changes.Add(new TestChange(TestChangeKind.Merged, old.Version, merged.Version, TestPairing.Containment, old.PieceScore.Value));
                }
                else if (!old.SplitOld && !_headNotAnalyzed)
                {
                    // A test may have moved into the unanalyzed head side of a file (§3 rule 2).
                    changes.Add(new TestChange(TestChangeKind.Deleted, old.Version, null, ambiguousWith: Versions(old.AmbiguousWith)));
                }
            }

            foreach (Node @new in _new)
            {
                if (@new.Pair is not null)
                    continue;

                if (@new.PieceOf is { } split && @new.InSplit)
                {
                    changes.Add(new TestChange(
                        TestChangeKind.Split, split.Version, @new.Version, TestPairing.Containment, @new.PieceScore.Value, isPrimary: @new.IsPrimaryPiece));
                }
                else if (!@new.MergeNew && !_baseNotAnalyzed)
                {
                    changes.Add(new TestChange(TestChangeKind.Added, null, @new.Version, ambiguousWith: Versions(@new.AmbiguousWith)));
                }
            }
        }

        private static TestVersion[] Versions(List<Node> nodes) =>
            [.. nodes.Select(n => n.Version).Order(Comparer<TestVersion>.Create(CompareVersions))];

        private static TestChangeKind KindOf(Node old, Node @new)
        {
            if (old.File != @new.File)
                return TestChangeKind.Moved;
            if (!string.Equals(old.Test.Name, @new.Test.Name, StringComparison.Ordinal))
                return TestChangeKind.Renamed;
            return SameFacts(old.Test, @new.Test) ? TestChangeKind.Unchanged : TestChangeKind.Modified;
        }

        // §6.1: equal canonical JSON once every span and text is removed.
        private static bool SameFacts(TestFacts old, TestFacts @new) =>
            JsonNode.DeepEquals(WithoutSpans(FactsJson.TestNode(old)), WithoutSpans(FactsJson.TestNode(@new)));

        private static JsonNode? WithoutSpans(JsonNode? node)
        {
            switch (node)
            {
                case JsonObject obj:
                    obj.Remove("span");
                    obj.Remove("text");
                    foreach (KeyValuePair<string, JsonNode?> property in obj)
                        WithoutSpans(property.Value);
                    break;
                case JsonArray array:
                    foreach (JsonNode? item in array)
                        WithoutSpans(item);
                    break;
            }

            return node;
        }

        // Groups in first-seen order, so the walk follows the nodes' path and span order.
        private static Dictionary<string, List<Node>> Group(IEnumerable<Node> nodes, Func<Node, string> key)
        {
            Dictionary<string, List<Node>> groups = new(StringComparer.Ordinal);
            foreach (Node node in nodes)
            {
                ref List<Node>? list = ref CollectionsMarshal.GetValueRefOrAddDefault(groups, key(node), out _);
                (list ??= []).Add(node);
            }

            return groups;
        }
    }

    private static int Intersect(int[] left, int[] right)
    {
        int i = 0;
        int j = 0;
        int shared = 0;
        while (i < left.Length && j < right.Length)
        {
            int order = left[i].CompareTo(right[j]);
            if (order == 0)
            {
                shared++;
                i++;
                j++;
            }
            else if (order < 0)
            {
                i++;
            }
            else
            {
                j++;
            }
        }

        return shared;
    }
}
