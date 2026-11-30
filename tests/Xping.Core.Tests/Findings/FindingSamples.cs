// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Session.Models.Executions;

namespace Xping.Core.Tests.Findings;

/// <summary>Small builders for findings tests.</summary>
internal static class FindingSamples
{
    public static Evidence DiffEvidence(string text = "Seen in the diff.") =>
        new("sample", EvidenceSource.Diff, new Dictionary<string, EvidenceValue>(), text);

    public static Span Line(int line) => new() { Line = line, Column = 1, EndLine = line + 1, EndColumn = 1 };

    public static Span At(int line, int column) =>
        new() { Line = line, Column = column, EndLine = line, EndColumn = column + 1 };

    public static Finding FileFinding(
        string ruleId,
        string path,
        FindingLocation? location = null,
        string? discriminator = null) =>
        new(
            FindingIds.ForFile(ruleId, path, discriminator),
            ruleId,
            new FileSubject(path),
            location is null ? [] : [location],
            "Something changed.",
            [DiffEvidence()],
            DetectionConfidence.High);

    public static Finding FileFindingWithoutLocation(string ruleId, string path) =>
        new(
            FindingIds.ForFile(ruleId, path, null),
            ruleId,
            new FileSubject(path),
            [],
            "Something changed.",
            [DiffEvidence()],
            DetectionConfidence.High);

    public static TestExecution Execution(
        string key,
        string fullyQualifiedName = "Shop.Tests.CartTests.AddsItem",
        string? fingerprint = null,
        string? concreteClass = null,
        string? caseId = null,
        string? target = null,
        SourceLocation? source = null) =>
        new()
        {
            Identity = new TestIdentity
            {
                Key = key,
                KeyKind = fingerprint is null ? IdentityKeyKind.Fqn : IdentityKeyKind.Fingerprint,
                Fingerprint = fingerprint,
                FullyQualifiedName = fullyQualifiedName,
                ConcreteClass = concreteClass,
                CaseId = caseId,
                Source = source,
            },
            Target = target,
            Attempt = Attempt.Initial,
            Outcome = TestOutcome.Failed,
        };

    public static Finding ResultsFinding(TestExecution execution, string? discriminator = null) =>
        new(
            FindingIds.ForExecution(RuleIds.FailureTriage, execution.Identity.Key, discriminator),
            RuleIds.FailureTriage,
            TestSubject.From(execution),
            FindingLocation.FromSession(execution.Identity.Source) is { } location ? [location] : [],
            "Failed.",
            [new Evidence("failure", EvidenceSource.Results, new Dictionary<string, EvidenceValue>(), "Failed once.")],
            DetectionConfidence.High);
}
