// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;

namespace Xping.Core.Findings;

/// <summary>What a finding is about (Spec 004 §4.1): a test or a file.</summary>
public abstract record FindingSubject
{
    private protected FindingSubject()
    {
    }

    /// <summary>The anchor the finding ID hashes (§5).</summary>
    internal abstract string Anchor { get; }
}

/// <summary>Which kind of key a <see cref="TestSubject"/> holds.</summary>
public enum SubjectOrigin
{
    /// <summary>A declaration key, from static facts.</summary>
    Facts,

    /// <summary>An execution key, from test results.</summary>
    Results,
}

/// <summary>
/// A finding about one test (Spec 004 §4.1). Built only by its <c>From</c> methods, so every rule
/// fills it the same way.
/// </summary>
public sealed record TestSubject : FindingSubject
{
    // Internal, not private, only so the rule harness's self-tests can build a malformed subject.
    internal TestSubject(
        string key,
        SubjectOrigin origin,
        string name,
        string? fingerprint,
        string? caseId,
        string? previousName,
        string declaringName,
        bool onHead,
        TestVersion? version = null)
    {
        Key = key;
        Origin = origin;
        Name = name;
        Fingerprint = fingerprint;
        CaseId = caseId;
        PreviousName = previousName;
        DeclaringName = declaringName;
        OnHead = onHead;
        Version = version;
    }

    /// <summary>The Spec 002 key: a declaration key from facts, an execution key from results.</summary>
    public string Key { get; }

    /// <summary>Which kind of key <see cref="Key"/> is.</summary>
    public SubjectOrigin Origin { get; }

    /// <summary>The declaring name from facts, or the run name from results.</summary>
    public string Name { get; }

    /// <summary>The fingerprint, when known.</summary>
    public string? Fingerprint { get; }

    /// <summary>The case ID, when known.</summary>
    public string? CaseId { get; }

    /// <summary>The old name when the test was renamed or moved; never set for a merge.</summary>
    public string? PreviousName { get; }

    /// <summary>
    /// The test's name in its declaring class, without parameters or case ID: the facts name, or
    /// the results' <c>fullyQualifiedName</c>. What a config <c>test</c> suppression matches
    /// (Spec 005 §6.2). Not part of the key or ID.
    /// </summary>
    public string DeclaringName { get; }

    /// <summary>
    /// False only for a deleted test's subject: it has no head version, so a suppression new in
    /// the pull request doesn't apply to it (Spec 005 §6.2). Not part of the key or ID.
    /// </summary>
    public bool OnHead { get; }

    /// <summary>
    /// The subject version of a facts subject (Spec 004 §4.1): the change's new version, or the old one
    /// for a deleted test. Null for a results subject. Spec 019 reads its inline suppressions
    /// (Spec 019 §6.1). Not serialized, and not part of the key, the ID or equality.
    /// </summary>
    public TestVersion? Version { get; }

    /// <inheritdoc />
    internal override string Anchor => Key;

    /// <inheritdoc />
    /// <remarks>Leaves out <see cref="Version"/>: a subject compares the same with or without it.</remarks>
    public bool Equals(TestSubject? other) =>
        other is not null
        && string.Equals(Key, other.Key, StringComparison.Ordinal)
        && Origin == other.Origin
        && string.Equals(Name, other.Name, StringComparison.Ordinal)
        && string.Equals(Fingerprint, other.Fingerprint, StringComparison.Ordinal)
        && string.Equals(CaseId, other.CaseId, StringComparison.Ordinal)
        && string.Equals(PreviousName, other.PreviousName, StringComparison.Ordinal)
        && string.Equals(DeclaringName, other.DeclaringName, StringComparison.Ordinal)
        && OnHead == other.OnHead;

    /// <inheritdoc />
    public override int GetHashCode()
    {
        HashCode hash = default;
        hash.Add(Key, StringComparer.Ordinal);
        hash.Add(Origin);
        hash.Add(Name, StringComparer.Ordinal);
        hash.Add(Fingerprint, StringComparer.Ordinal);
        hash.Add(CaseId, StringComparer.Ordinal);
        hash.Add(PreviousName, StringComparer.Ordinal);
        hash.Add(DeclaringName, StringComparer.Ordinal);
        hash.Add(OnHead);
        return hash.ToHashCode();
    }

    /// <summary>
    /// The subject of a facts finding: the declaration key of the change's subject version (the new
    /// one, or the old one for a deleted test), its declaring name and the version itself. Sets the previous name when the
    /// paired old version had another name, except for a merge: it has no single old name, and every
    /// change of one merge must give the same subject (§4.1, fold).
    /// </summary>
    /// <param name="change">The test change.</param>
    /// <returns>The subject.</returns>
    public static TestSubject From(TestChange change)
    {
        ArgumentNullException.ThrowIfNull(change);
        TestFacts test = change.Subject.Test;
        string? previousName = change is { Kind: not TestChangeKind.Merged, Old: { } old, New: not null }
            && !string.Equals(old.Test.Name, test.Name, StringComparison.Ordinal)
            ? old.Test.Name
            : null;
        return new TestSubject(
            DeclarationKeys.Subject(test),
            SubjectOrigin.Facts,
            test.Name,
            test.Fingerprint,
            caseId: null,
            previousName,
            declaringName: test.Name,
            onHead: change.New is not null,
            version: change.Subject);
    }

    /// <summary>The subject of a results finding: the stored execution key and the run name.</summary>
    /// <param name="execution">The execution.</param>
    /// <returns>The subject.</returns>
    public static TestSubject From(TestExecution execution)
    {
        ArgumentNullException.ThrowIfNull(execution);
        TestIdentity identity = execution.Identity;
        return new TestSubject(
            identity.Key,
            SubjectOrigin.Results,
            IdentityKeys.RunName(identity.FullyQualifiedName, identity.ConcreteClass),
            identity.Fingerprint,
            identity.CaseId,
            previousName: null,
            declaringName: identity.FullyQualifiedName,
            onHead: true);
    }
}

/// <summary>A finding about a file, not a test (Spec 004 §4.1).</summary>
public sealed record FileSubject : FindingSubject
{
    /// <summary>Creates a file subject.</summary>
    /// <param name="path">The repo-relative path.</param>
    public FileSubject(string path)
    {
        Path = RepoPaths.Require(path, nameof(path));
    }

    /// <summary>The repo-relative path.</summary>
    public string Path { get; }

    /// <inheritdoc />
    internal override string Anchor => FindingIds.FileAnchor(Path);
}
