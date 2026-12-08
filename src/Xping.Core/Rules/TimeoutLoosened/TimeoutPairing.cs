// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.TimeoutLoosened;

/// <summary>What happened to an old limit (Spec 029 §5.1), in §6's priority order.</summary>
internal enum TimeoutChangeKind
{
    /// <summary>The limit is gone.</summary>
    Removed,

    /// <summary>The limit was replaced by an explicit infinite one.</summary>
    Unbounded,

    /// <summary>The limit got at least <see cref="TimeoutLoosenedRule.RaisedRatio"/> times larger.</summary>
    Raised,
}

/// <summary>One limit of one version of a group.</summary>
/// <param name="Version">The version's index on its side of the group.</param>
/// <param name="Index">The limit's position in the version's fact order.</param>
/// <param name="Owner">The version.</param>
/// <param name="Limit">The limit.</param>
internal sealed record LimitRef(int Version, int Index, TestVersion Owner, TimeoutFact Limit);

/// <summary>One signal (Spec 029 §6): a fired pair or a removed limit.</summary>
/// <param name="Change">What happened.</param>
/// <param name="Old">The old limit; for a merged signal, the first in group order.</param>
/// <param name="New">The new limit; null for a removal.</param>
/// <param name="High">Whether the signal's confidence is <c>high</c>.</param>
internal sealed record TimeoutSignal(TimeoutChangeKind Change, LimitRef Old, LimitRef? New, bool High)
{
    /// <summary><c>n / o</c> for a raise from more than 0; null otherwise.</summary>
    public double? Ratio =>
        Change == TimeoutChangeKind.Raised && TimeoutPairing.Declared(Old.Limit) is double o and > 0
            ? TimeoutPairing.Declared(New!.Limit)!.Value / o
            : null;
}

/// <summary>Pairs a group's old and new limits and turns them into signals (Spec 029 §4–§6).</summary>
internal static class TimeoutPairing
{
    private const string ElapsedAssertion = "elapsedAssertion";

    /// <summary>The group's signals, in priority order (§6).</summary>
    /// <param name="group">The group.</param>
    /// <param name="newHelperCall">Whether the group has a new helper call (§5.2).</param>
    /// <returns>The signals; empty when nothing fired.</returns>
    public static IReadOnlyList<TimeoutSignal> Signals(ChangeGroup group, bool newHelperCall)
    {
        LimitRef[][] old = Limits(group.Old);
        LimitRef[][] @new = Limits(group.New);

        List<VersionPair> pairs = [];
        for (int i = 0; i < old.Length; i++)
        {
            for (int j = 0; j < @new.Length; j++)
                pairs.Add(new VersionPair(old[i], @new[j]));
        }

        // Passes 1–2 everywhere first, so a limit a split piece kept can't be paired with an
        // unrelated limit of another source in another piece (§5). The same source still pairs:
        // a piece that raised the limit another piece kept is a raise (§4).
        foreach (VersionPair pair in pairs)
        {
            pair.Run(ElapsedBySubject, excluded: null);
            pair.Run(Unchanged, excluded: null);
        }

        HashSet<(int, int)> kept = [.. pairs.SelectMany(p => p.Paired().Select(x => (x.Old.Version, x.Old.Index)))];
        foreach (VersionPair pair in pairs)
        {
            pair.Run(SameSourceKnown, excluded: null);
            pair.Run(SameSourceRest, excluded: null);
            pair.Run(AnySourceKnown, kept);
        }

        List<Raw> raw = [];
        for (int p = 0; p < pairs.Count; p++)
        {
            foreach ((LimitRef o, LimitRef n) in pairs[p].Paired())
            {
                if (Compare(o.Limit, n.Limit) is { } change)
                    raw.Add(new Raw(new TimeoutSignal(change, o, n, High: true), p));
            }
        }

        // Removed only when unpaired in every version pair the old version takes part in.
        HashSet<(int, int)> pairedAnywhere = [.. pairs.SelectMany(p => p.Paired().Select(x => (x.Old.Version, x.Old.Index)))];
        foreach (LimitRef o in old.SelectMany(v => v))
        {
            if (pairedAnywhere.Contains((o.Version, o.Index)))
                continue;

            switch (o.Limit.Value.Kind)
            {
                case TimeoutValueKind.Declared when Declared(o.Limit) is not null:
                    raw.Add(new Raw(new TimeoutSignal(TimeoutChangeKind.Removed, o, null, High: !newHelperCall), -1 - o.Version));
                    break;
                case TimeoutValueKind.Infinite:
                    break;
                default:
                    raw.Add(new Raw(new TimeoutSignal(TimeoutChangeKind.Removed, o, null, High: false), -1 - o.Version));
                    break;
            }
        }

        return [.. Merge(raw).Order(Priority)];
    }

    /// <summary>A limit's milliseconds when it is <c>declared</c> with a usable value; null otherwise.</summary>
    public static double? Declared(TimeoutFact limit) =>
        limit.Value is { Kind: TimeoutValueKind.Declared, Ms: { } ms } && double.IsFinite(ms) && ms >= 0 ? ms : null;

    private static bool IsInfinite(TimeoutFact limit) => limit.Value.Kind == TimeoutValueKind.Infinite;

    // A `declared` value without usable milliseconds can't be compared: it reads as unresolved.
    private static bool IsKnown(TimeoutFact limit) => Declared(limit) is not null || IsInfinite(limit);

    // §5.1's table.
    private static TimeoutChangeKind? Compare(TimeoutFact old, TimeoutFact @new)
    {
        if (Declared(old) is not { } o)
            return null;
        if (IsInfinite(@new))
            return TimeoutChangeKind.Unbounded;
        if (Declared(@new) is { } n && n > o && (o == 0 || n / o >= TimeoutLoosenedRule.RaisedRatio))
            return TimeoutChangeKind.Raised;
        return null;
    }

    private static bool SameSource(TimeoutFact a, TimeoutFact b) => string.Equals(a.Source, b.Source, StringComparison.Ordinal);

    private static bool SameValue(TimeoutFact a, TimeoutFact b) =>
        a.Value.Kind == b.Value.Kind && Nullable.Equals(a.Value.Ms, b.Value.Ms);

    private static bool ElapsedBySubject(TimeoutFact o, TimeoutFact n) =>
        o.Source == ElapsedAssertion && n.Source == ElapsedAssertion
        && o.Subject is not null && string.Equals(o.Subject, n.Subject, StringComparison.Ordinal);

    private static bool Unchanged(TimeoutFact o, TimeoutFact n) =>
        SameSource(o, n) && SameValue(o, n) && string.Equals(o.Text, n.Text, StringComparison.Ordinal);

    private static bool SameSourceKnown(TimeoutFact o, TimeoutFact n) => SameSource(o, n) && IsKnown(o) && IsKnown(n);

    private static bool SameSourceRest(TimeoutFact o, TimeoutFact n) => SameSource(o, n);

    // An old "no limit" must not use up a new limit that replaced a real one.
    private static bool AnySourceKnown(TimeoutFact o, TimeoutFact n) => Declared(o) is not null && IsKnown(n);

    // §4: each version's limits in fact order (by span); ties keep a fixed order.
    private static LimitRef[][] Limits(IReadOnlyList<TestVersion> versions) =>
    [
        .. versions.Select((version, v) => version.Test.Timeouts
            .OrderBy(t => t.Span, Comparer<Span>.Create(Span.Compare))
            .ThenBy(t => t.Source, StringComparer.Ordinal)
            .ThenBy(t => t.Text, StringComparer.Ordinal)
            .ThenBy(t => t.Value.Kind)
            .ThenBy(t => t.Value.Ms)
            .Select((limit, k) => new LimitRef(v, k, version, limit))
            .ToArray()),
    ];

    // §4: signals from different version pairs are one when they share the old limit, or when
    // their old limits are equal and they share the new limit or are both removals. Signals of one
    // version pair are never merged.
    private static List<TimeoutSignal> Merge(List<Raw> raw)
    {
        List<List<Raw>> clusters = [];
        foreach (Raw signal in raw
            .OrderBy(r => r.Signal.Old.Version)
            .ThenBy(r => r.Signal.Old.Index)
            .ThenBy(r => r.Signal.New?.Version ?? -1)
            .ThenBy(r => r.Signal.New?.Index ?? -1))
        {
            List<Raw>? cluster = clusters.FirstOrDefault(c =>
                c.TrueForAll(m => m.VersionPair != signal.VersionPair)
                && c.Exists(m => SameSignal(m.Signal, signal.Signal)));
            if (cluster is null)
                clusters.Add([signal]);
            else
                cluster.Add(signal);
        }

        return
        [
            .. clusters.Select(c => c.Select(r => r.Signal).Order(Priority).First() with { Old = c[0].Signal.Old }),
        ];
    }

    private static bool SameSignal(TimeoutSignal a, TimeoutSignal b)
    {
        if (a.Old == b.Old)
            return true;
        bool equalOld = SameSource(a.Old.Limit, b.Old.Limit) && SameValue(a.Old.Limit, b.Old.Limit)
            && string.Equals(a.Old.Limit.Text, b.Old.Limit.Text, StringComparison.Ordinal);
        bool sameNew = a.New is not null && a.New == b.New;
        bool bothRemoved = a.Change == TimeoutChangeKind.Removed && b.Change == TimeoutChangeKind.Removed;
        return equalOld && (sameNew || bothRemoved);
    }

    // §6: high first; removed, unbounded, raised; a declared old limit first; from 0, then the
    // larger ratio; old-side order. The new side last, so the order is total.
    private static readonly Comparer<TimeoutSignal> Priority = Comparer<TimeoutSignal>.Create((a, b) =>
    {
        int order = b.High.CompareTo(a.High);
        if (order == 0)
            order = a.Change.CompareTo(b.Change);
        if (order == 0)
            order = (Declared(a.Old.Limit) is null).CompareTo(Declared(b.Old.Limit) is null);
        if (order == 0 && a.Change == TimeoutChangeKind.Raised)
        {
            order = (a.Ratio is not null).CompareTo(b.Ratio is not null);
            if (order == 0 && a.Ratio is { } ra && b.Ratio is { } rb)
                order = rb.CompareTo(ra);
        }

        if (order == 0)
            order = a.Old.Version.CompareTo(b.Old.Version);
        if (order == 0)
            order = a.Old.Index.CompareTo(b.Old.Index);
        if (order == 0)
            order = (a.New?.Version ?? -1).CompareTo(b.New?.Version ?? -1);
        if (order == 0)
            order = (a.New?.Index ?? -1).CompareTo(b.New?.Index ?? -1);
        return order;
    });

    // A signal and the version pair it came from; a removal's is its old version (negative).
    private sealed record Raw(TimeoutSignal Signal, int VersionPair);

    // One old version against one new version: §5's passes, each in fact order on both sides.
    private sealed class VersionPair
    {
        private readonly LimitRef[] _old;
        private readonly LimitRef[] _new;
        private readonly int[] _oldToNew;
        private readonly bool[] _newUsed;
        private readonly bool _oneTimerEachSide;

        public VersionPair(LimitRef[] old, LimitRef[] @new)
        {
            _old = old;
            _new = @new;
            _oldToNew = [.. old.Select(_ => -1)];
            _newUsed = new bool[@new.Length];
            _oneTimerEachSide = Timers(old) == 1 && Timers(@new) == 1;
        }

        public void Run(Func<TimeoutFact, TimeoutFact, bool> match, HashSet<(int, int)>? excluded)
        {
            for (int k = 0; k < _old.Length; k++)
            {
                LimitRef o = _old[k];
                if (_oldToNew[k] >= 0 || excluded?.Contains((o.Version, o.Index)) == true)
                    continue;

                for (int m = 0; m < _new.Length; m++)
                {
                    if (_newUsed[m] || !match(o.Limit, _new[m].Limit) || !TimersAllow(o.Limit, _new[m].Limit))
                        continue;

                    _oldToNew[k] = m;
                    _newUsed[m] = true;
                    break;
                }
            }
        }

        public IEnumerable<(LimitRef Old, LimitRef New)> Paired()
        {
            for (int k = 0; k < _old.Length; k++)
            {
                if (_oldToNew[k] >= 0)
                    yield return (_old[k], _new[_oldToNew[k]]);
            }
        }

        // Two elapsed bounds on different timers pair only when each is its side's only timer: a
        // renamed stopwatch is still compared, a bound on `sw` and one on `total` never are.
        private bool TimersAllow(TimeoutFact o, TimeoutFact n) =>
            !(o.Source == ElapsedAssertion && n.Source == ElapsedAssertion
                && o.Subject is not null && n.Subject is not null
                && !string.Equals(o.Subject, n.Subject, StringComparison.Ordinal))
            || _oneTimerEachSide;

        private static int Timers(LimitRef[] limits) =>
            limits.Count(l => l.Limit.Source == ElapsedAssertion && l.Limit.Subject is not null);
    }
}
