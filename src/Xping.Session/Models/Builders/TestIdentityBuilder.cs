// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;
using Xping.Session.Models.Executions;

namespace Xping.Session.Models.Builders;

/// <summary>
/// Builds <see cref="TestIdentity"/> instances, including the identity key every producer must
/// agree on (Spec 002 §3). Blank values are recorded as absent.
/// </summary>
public sealed class TestIdentityBuilder
{
    private string? _fullyQualifiedName;
    private string? _fingerprint;
    private string? _concreteClass;
    private string? _caseId;
    private CaseIdSource? _caseIdSource;
    private string? _displayName;
    private string? _assembly;
    private SourceLocation? _source;

    /// <summary>Sets the fully qualified name. Required.</summary>
    /// <param name="fullyQualifiedName">
    /// <c>Namespace.Class.Method</c> where the method is declared; the class it ran on when the
    /// producer can't tell.
    /// </param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithFullyQualifiedName(string fullyQualifiedName)
    {
        _fullyQualifiedName = Present(fullyQualifiedName);
        return this;
    }

    /// <summary>Sets the fingerprint. It is trimmed (<see cref="Fingerprints.Normalize"/>); blank is absent.</summary>
    /// <param name="fingerprint">The value, as written.</param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithFingerprint(string? fingerprint)
    {
        _fingerprint = Fingerprints.Normalize(fingerprint);
        return this;
    }

    /// <summary>
    /// Sets the class the test ran on. Recorded only when it differs from the declaring class (the
    /// fully qualified name's class), so passing the declaring class changes nothing.
    /// </summary>
    /// <param name="concreteClass">The class.</param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithConcreteClass(string? concreteClass)
    {
        _concreteClass = Present(concreteClass);
        return this;
    }

    /// <summary>Sets the case of a parameterized test.</summary>
    /// <param name="caseId">The case ID.</param>
    /// <param name="source">Where the case ID came from.</param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithCaseId(string? caseId, CaseIdSource source)
    {
        _caseId = string.IsNullOrEmpty(caseId) ? null : caseId;
        _caseIdSource = _caseId is null ? null : source;
        return this;
    }

    /// <summary>Sets the display name, raw.</summary>
    /// <param name="displayName">The display name.</param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithDisplayName(string? displayName)
    {
        _displayName = Present(displayName);
        return this;
    }

    /// <summary>Sets the test assembly or project name.</summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithAssembly(string? assembly)
    {
        _assembly = Present(assembly);
        return this;
    }

    /// <summary>Sets where the test is declared.</summary>
    /// <param name="file">The file, repo-relative. <c>\</c> becomes <c>/</c>.</param>
    /// <param name="line">The line, from 1.</param>
    /// <returns>This builder.</returns>
    public TestIdentityBuilder WithSource(string? file, int? line = null)
    {
        _source = Present(file) is { } path
            ? new SourceLocation { File = path.Replace('\\', '/'), Line = line is > 0 ? line : null }
            : null;
        return this;
    }

    /// <summary>Builds the identity.</summary>
    /// <returns>A new identity.</returns>
    /// <exception cref="InvalidOperationException">No fully qualified name was set.</exception>
    public TestIdentity Build()
    {
        string fullyQualifiedName = _fullyQualifiedName
            ?? throw new InvalidOperationException("A test identity needs a fully qualified name.");

        // A concrete class equal to the declaring one is not an inherited test: recording it would
        // give the same test a second key (an '@' part) depending on how the producer filled it in.
        string? concreteClass = string.Equals(_concreteClass, IdentityKeys.ClassOf(fullyQualifiedName), StringComparison.Ordinal)
            ? null
            : _concreteClass;

        string key = _fingerprint is null
            ? IdentityKeys.ForRunName(IdentityKeys.RunName(fullyQualifiedName, concreteClass), _caseId)
            : IdentityKeys.ForFingerprint(_fingerprint, concreteClass, _caseId);

        return new TestIdentity
        {
            Key = key,
            KeyKind = _fingerprint is null ? IdentityKeyKind.Fqn : IdentityKeyKind.Fingerprint,
            Fingerprint = _fingerprint,
            FullyQualifiedName = fullyQualifiedName,
            ConcreteClass = concreteClass,
            CaseId = _caseId,
            CaseIdSource = _caseIdSource,
            DisplayName = _displayName,
            Assembly = _assembly,
            Source = _source,
        };
    }

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
