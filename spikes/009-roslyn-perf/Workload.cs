// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;

namespace Xping.Spikes.RoslynPerf;

/// <summary>
/// The work for one file side, with the preprocessor policy picked in phase 1 (P4: parse with no
/// symbols, and again with every symbol the file's conditions name when it has any).
/// </summary>
internal static class Workload
{
    /// <summary>Identity scan (L1), P4. No tree is kept.</summary>
    /// <returns>Test methods found, so the work can't be optimized away.</returns>
    public static int IdentityScan(string text)
    {
        SyntaxTree tree = Walkers.Parse(text);
        List<TestMethod> tests = Walkers.FindTests(tree);
        if (!Preprocessor.HasConditionals(tree))
            return tests.Count;

        HashSet<int> seen = [.. tests.Select(t => t.Position)];
        SyntaxTree all = Walkers.Parse(text, Walkers.Options(Preprocessor.NamedSymbols(tree)));
        return tests.Count + Walkers.FindTests(all).Count(t => seen.Add(t.Position));
    }

    /// <summary>A changed test file side: L2 over every test in either P4 tree.</summary>
    public static int TestFile(string text)
    {
        SyntaxTree tree = Walkers.Parse(text);
        List<TestMethod> tests = Walkers.FindTests(tree);
        int facts = tests.Sum(Walkers.WalkFacts);
        if (!Preprocessor.HasConditionals(tree))
            return facts + tests.Count;

        HashSet<int> seen = [.. tests.Select(t => t.Position)];
        SyntaxTree all = Walkers.Parse(text, Walkers.Options(Preprocessor.NamedSymbols(tree)));
        List<TestMethod> extra = [.. Walkers.FindTests(all).Where(t => seen.Add(t.Position))];
        return facts + extra.Sum(Walkers.WalkFacts) + tests.Count + extra.Count;
    }

    /// <summary>A changed production file side: L0 plus the types it declares.</summary>
    public static int ProductionFile(string text) => Walkers.DeclaredTypes(Walkers.Parse(text)).Count;

    /// <summary>Runs <paramref name="work"/> over the items, sequentially or on up to <paramref name="parallel"/> threads.</summary>
    public static long Run(IReadOnlyList<string> items, Func<string, int> work, int parallel)
    {
        if (parallel <= 1)
            return items.Sum(i => (long)work(i));

        long total = 0;
        Parallel.ForEach(items, new ParallelOptions { MaxDegreeOfParallelism = parallel }, i => Interlocked.Add(ref total, work(i)));
        return total;
    }
}
