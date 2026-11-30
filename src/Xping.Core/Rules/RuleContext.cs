// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules;

/// <summary>
/// Everything available in this run (Spec 004 §7). Built once by the CLI. Null means not available
/// in this run.
/// </summary>
/// <param name="TestChanges">The paired tests of the change set.</param>
/// <param name="ChangedFiles">The changed files with their roles.</param>
/// <param name="Results">The test results of this run.</param>
/// <param name="Baselines">History from the default branch.</param>
/// <param name="PullRequestText">The pull request's text.</param>
/// <param name="FingerprintSearch">Fingerprint uses on head.</param>
public sealed record RuleInputs(
    IReadOnlyList<TestChange>? TestChanges = null,
    IReadOnlyList<ChangedFile>? ChangedFiles = null,
    TestRun? Results = null,
    IBaselineSource? Baselines = null,
    PullRequestText? PullRequestText = null,
    IFingerprintSearch? FingerprintSearch = null);

/// <summary>
/// What one rule sees (Spec 004 §7): the run's inputs, limited to the ones its descriptor declares.
/// Built per rule by the engine (Spec 018) or the test harness.
/// </summary>
public sealed class RuleContext
{
    private readonly RuleDescriptor _rule;
    private readonly RuleInputs _inputs;

    /// <summary>Creates the context of one rule.</summary>
    /// <param name="rule">The rule's descriptor; its inputs are the ones the rule may read.</param>
    /// <param name="inputs">Everything available in this run.</param>
    public RuleContext(RuleDescriptor rule, RuleInputs inputs)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(inputs);
        _rule = rule;
        _inputs = inputs;
    }

    /// <summary>The paired tests of the change set; null when not available.</summary>
    /// <exception cref="UndeclaredRuleInputException">The rule doesn't declare it.</exception>
    public IReadOnlyList<TestChange>? TestChanges => Read(RuleInput.TestChanges, _inputs.TestChanges);

    /// <summary>The changed files with their roles; null when not available.</summary>
    /// <exception cref="UndeclaredRuleInputException">The rule doesn't declare it.</exception>
    public IReadOnlyList<ChangedFile>? ChangedFiles => Read(RuleInput.ChangedFiles, _inputs.ChangedFiles);

    /// <summary>The test results of this run; null when not available.</summary>
    /// <exception cref="UndeclaredRuleInputException">The rule doesn't declare it.</exception>
    public TestRun? Results => Read(RuleInput.Results, _inputs.Results);

    /// <summary>History from the default branch; null when not available.</summary>
    /// <exception cref="UndeclaredRuleInputException">The rule doesn't declare it.</exception>
    public IBaselineSource? Baselines => Read(RuleInput.Baselines, _inputs.Baselines);

    /// <summary>The pull request's text; null when not available.</summary>
    /// <exception cref="UndeclaredRuleInputException">The rule doesn't declare it.</exception>
    public PullRequestText? PullRequestText => Read(RuleInput.PullRequestText, _inputs.PullRequestText);

    /// <summary>Fingerprint uses on head; null when not available.</summary>
    /// <exception cref="UndeclaredRuleInputException">The rule doesn't declare it.</exception>
    public IFingerprintSearch? FingerprintSearch => Read(RuleInput.FingerprintSearch, _inputs.FingerprintSearch);

    private T? Read<T>(RuleInput input, T? value)
        where T : class =>
        _rule.Inputs.Any(requirement => requirement.Input == input)
            ? value
            : throw new UndeclaredRuleInputException(_rule.Id, input);
}

/// <summary>A rule read an input its descriptor doesn't declare (Spec 004 §6.2). A rule bug.</summary>
public sealed class UndeclaredRuleInputException : InvalidOperationException
{
    /// <summary>Creates the exception for a rule and an input.</summary>
    /// <param name="ruleId">The rule's ID.</param>
    /// <param name="input">The input it read.</param>
    public UndeclaredRuleInputException(string ruleId, RuleInput input)
        : base($"Rule {ruleId} read the input {input}, which it doesn't declare.")
    {
        RuleId = ruleId;
        Input = input;
    }

    /// <summary>Creates the exception.</summary>
    public UndeclaredRuleInputException()
    {
    }

    /// <summary>Creates the exception with a message.</summary>
    /// <param name="message">The message.</param>
    public UndeclaredRuleInputException(string message)
        : base(message)
    {
    }

    /// <summary>Creates the exception with a message and a cause.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public UndeclaredRuleInputException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The rule's ID; null when not given.</summary>
    public string? RuleId { get; }

    /// <summary>The input it read; null when not given.</summary>
    public RuleInput? Input { get; }
}
