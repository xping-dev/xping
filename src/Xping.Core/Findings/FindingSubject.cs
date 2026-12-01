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
        bool onHead)
    {
        Key = key;
        Origin = origin;
        Name = name;
        Fingerprint = fingerprint;
        CaseId = caseId;
        PreviousName = previousName;
        DeclaringName = declaringName;
        OnHead = onHead;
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

    /// <inheritdoc />
    internal override string Anchor => Key;

    /// <summary>
    /// The subject of a facts finding: the declaration key of the change's subject version (the new
    /// one, or the old one for a deleted test) and its declaring name. Sets the previous name when the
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
            onHead: change.New is not null);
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
