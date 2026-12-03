// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session.Identity;

/// <summary>
/// Gives producers without source (TRX, JUnit) the fingerprint of a test they report (Spec 002 §6.3).
/// </summary>
public interface IFingerprintLookup
{
    /// <summary>Finds the fingerprint of the test a result reported.</summary>
    /// <param name="runName">
    /// The canonical run name the result reported (Spec 002 §4). Implementations compare its open
    /// form (<see cref="TestNames.Open"/>).
    /// </param>
    /// <param name="hasCaseId">
    /// Whether the result gave a case ID (Spec 002 §5). An unparsable argument list counts as one.
    /// </param>
    /// <returns>
    /// The entry, or null when the test isn't known or the join is unsafe. The entry's fingerprint
    /// is null when the test has none.
    /// </returns>
    FingerprintEntry? Find(string runName, bool hasCaseId);
}

/// <summary>What the source says about one test (Spec 002 §6.3).</summary>
/// <param name="Fingerprint">
/// The fingerprint, normalized (<see cref="Fingerprints.Normalize"/>); null when the test has none.
/// Such an entry still gives a result its declaring name, and still makes a run name it shares with
/// another entry ambiguous (Spec 012 §9.4).
/// </param>
/// <param name="DeclaringFullyQualifiedName">
/// The canonical name of the method where it is declared (open generics in arity form). Differs
/// from the run name for an inherited test.
/// </param>
/// <param name="IsParameterized">Whether the method takes parameters.</param>
public sealed record FingerprintEntry(string? Fingerprint, string DeclaringFullyQualifiedName, bool IsParameterized);

/// <summary>
/// The one <see cref="IFingerprintLookup"/>: an immutable map from run names to what the source
/// says about them. Source scans and metadata readers only produce the pairs; the rules that keep a
/// wrong fingerprint off a test live here.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>An ambiguous run name (two different entries, e.g. two projects with the same FQN or
/// NUnit overloads) gets no fingerprint: no fingerprint loses only the rename-proofing, a wrong one
/// mixes two histories.</item>
/// <item>A result with a case ID joins only a parameterized method, and one without only a method
/// without parameters, so a custom display name read as a case never takes another test's
/// fingerprint (Spec 002 §4.3 step 5).</item>
/// <item>An entry without a fingerprint counts like any other: a run name declared twice, once
/// with a fingerprint and once without, is ambiguous (Spec 012 §9.4).</item>
/// </list>
/// </remarks>
public sealed class FingerprintLookup : IFingerprintLookup
{
    private readonly Dictionary<string, FingerprintEntry[]> _entries;

    private FingerprintLookup(Dictionary<string, FingerprintEntry[]> entries) => _entries = entries;

    /// <summary>A lookup that knows no test.</summary>
    public static FingerprintLookup Empty { get; } = From([]);

    /// <summary>Builds a lookup from run names and their entries.</summary>
    /// <param name="entries">
    /// One pair per test and class it runs on: an inherited test gives one pair per concrete class.
    /// Run names are compared in their open form (<see cref="TestNames.Open"/>). The same pair
    /// given twice counts once.
    /// </param>
    /// <returns>The lookup.</returns>
    public static FingerprintLookup From(IEnumerable<(string RunName, FingerprintEntry Entry)> entries)
    {
        if (entries is null)
            throw new ArgumentNullException(nameof(entries));

        Dictionary<string, FingerprintEntry[]> map = entries
            .GroupBy(e => TestNames.Open(e.RunName ?? throw new ArgumentException("A run name is missing.", nameof(entries))), StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.Select(e => e.Entry ?? throw new ArgumentException("An entry is missing.", nameof(entries))).Distinct().ToArray(),
                StringComparer.Ordinal);

        return new FingerprintLookup(map);
    }

    /// <inheritdoc/>
    public FingerprintEntry? Find(string runName, bool hasCaseId)
    {
        if (runName is null)
            throw new ArgumentNullException(nameof(runName));

        // Ambiguity is checked before the parameter rule: two overloads, one with parameters, must
        // not be told apart by a display name that may be a custom one.
        return _entries.TryGetValue(TestNames.Open(runName), out FingerprintEntry[]? found)
            && found.Length == 1
            && found[0].IsParameterized == hasCaseId
            ? found[0]
            : null;
    }
}
