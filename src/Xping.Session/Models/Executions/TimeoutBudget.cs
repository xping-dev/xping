// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Serialization;

namespace Xping.Session.Models.Executions;

/// <summary>
/// The timeout a test declared for itself. Xping records it; the test framework enforces it.
/// </summary>
public sealed record TimeoutBudget
{
    /// <summary>A test that declared it may run without limit.</summary>
    public static TimeoutBudget Infinite { get; } = new() { Kind = TimeoutBudgetKind.Infinite };

    /// <summary>Whether the test declared a finite or an unlimited timeout.</summary>
    public required TimeoutBudgetKind Kind { get; init; }

    /// <summary>The declared timeout, for <see cref="TimeoutBudgetKind.Declared"/>. Written as <c>ms</c>.</summary>
    [JsonPropertyName("ms")]
    public TimeSpan? Budget { get; init; }

    /// <summary>A test that declared a finite timeout.</summary>
    /// <param name="budget">The declared timeout.</param>
    /// <returns>The budget.</returns>
    public static TimeoutBudget Declared(TimeSpan budget) => new() { Kind = TimeoutBudgetKind.Declared, Budget = budget };
}

/// <summary>What kind of timeout a test declared.</summary>
public enum TimeoutBudgetKind
{
    /// <summary>A finite timeout, in <see cref="TimeoutBudget.Budget"/>.</summary>
    Declared,

    /// <summary>No limit. Differs from no declaration, which leaves the budget absent.</summary>
    Infinite,
}
