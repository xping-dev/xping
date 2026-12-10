// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A changed pipeline file, or one half of one whose kind changed (Spec 086 §4.1).</summary>
/// <param name="Path">The path findings are on: the head path, or the base path of a deleted file.</param>
/// <param name="RenamedTo">The head path when the file was renamed; null otherwise.</param>
/// <param name="Base">The base side; null when absent.</param>
/// <param name="Head">The head side; null when absent.</param>
/// <param name="Omitted">Why some text wasn't loaded; null when it was.</param>
internal sealed record PipelineFile(string Path, string? RenamedTo, PipelineSide? Base, PipelineSide? Head, ContentOmitted? Omitted)
{
    /// <summary>The base steps to pair: none when a side can't be read (§4.3).</summary>
    public IReadOnlyList<GateStep> BaseSteps => Base is { IsReadable: true } && Head is null or { IsReadable: true } ? Base.Steps : [];

    /// <summary>The head steps to pair.</summary>
    public IReadOnlyList<GateStep> HeadSteps => Head?.Steps ?? [];
}

/// <summary>A base gate step and the head one it became.</summary>
/// <param name="BaseFile">The base step's file.</param>
/// <param name="Base">The base step.</param>
/// <param name="HeadFile">The head step's file; null when it has none.</param>
/// <param name="Head">The head step; null when it was removed.</param>
internal sealed record StepPair(PipelineFile BaseFile, GateStep Base, PipelineFile? HeadFile, GateStep? Head);

/// <summary>Pairs base gate steps with head ones, in four passes (Spec 086 §5.4).</summary>
internal static class GateStepPairing
{
    /// <summary>Pairs the steps of every changed pipeline file.</summary>
    /// <param name="files">The files, by path.</param>
    /// <returns>One pair per base step, by file, then in source order.</returns>
    public static IReadOnlyList<StepPair> Pair(IReadOnlyList<PipelineFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        List<Slot> bases = [.. files.SelectMany(f => f.BaseSteps.Select(s => new Slot(f, s)))];
        List<Slot> heads = [.. files.SelectMany(f => f.HeadSteps.Select(s => new Slot(f, s)))];

        Pass(bases, heads, s => (s.File, s.Step.Job, s.Step.Runner, s.Step.Command.Text), First);
        Pass(bases, heads, s => (s.File, s.Step.Job, s.Step.Runner), MostSharedWords);
        Pass(bases, heads, s => (s.File, s.Step.Runner, s.Step.Command.Text), First);
        Pass(bases, heads, s => (s.Step.Runner, s.Step.Command.Text), FirstThatStillGates);

        return [.. bases.Select(b => new StepPair(b.File, b.Step, b.Match?.File, b.Match?.Step))];
    }

    private static void Pass<TKey>(List<Slot> bases, List<Slot> heads, Func<Slot, TKey> key, Func<Slot, List<Slot>, int> choose)
        where TKey : notnull
    {
        Dictionary<TKey, List<Slot>> free = heads.Where(h => h.Match is null).GroupBy(key).ToDictionary(g => g.Key, g => g.ToList());
        foreach (Slot step in bases.Where(b => b.Match is null))
        {
            if (!free.TryGetValue(key(step), out List<Slot>? candidates))
                continue;

            int at = candidates.Count == 0 ? -1 : choose(step, candidates);
            if (at < 0)
                continue;
            step.Match = candidates[at];
            candidates[at].Match = step;
            candidates.RemoveAt(at);
        }
    }

    private static int First(Slot step, List<Slot> candidates) => 0;

    private static int MostSharedWords(Slot step, List<Slot> candidates)
    {
        if (candidates.Count == 1)
            return 0;

        Dictionary<string, int> words = Words(step).CountBy(w => w, StringComparer.Ordinal).ToDictionary(StringComparer.Ordinal);
        int best = 0;
        int bestShared = -1;
        for (int i = 0; i < candidates.Count; i++)
        {
            int shared = Words(candidates[i])
                .CountBy(w => w, StringComparer.Ordinal)
                .Sum(w => Math.Min(w.Value, words.GetValueOrDefault(w.Key)));
            if (shared > bestShared)
                (best, bestShared) = (i, shared);
        }

        return best;
    }

    // A step that ran on pull requests isn't the same step in a workflow that doesn't.
    private static int FirstThatStillGates(Slot step, List<Slot> candidates) =>
        step.File.Base!.RunsOnPullRequests ? candidates.FindIndex(c => c.File.Head!.RunsOnPullRequests) : 0;

    private static string[] Words(Slot step) => step.Step.Command.Text.Split(' ');

    // A class: the same step can occur twice in one file, and each is its own.
    private sealed class Slot(PipelineFile file, GateStep step)
    {
        public PipelineFile File { get; } = file;

        public GateStep Step { get; } = step;

        public Slot? Match { get; set; }
    }
}
