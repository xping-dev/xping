// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Executions;

namespace Xping.Session.Store;

/// <summary>
/// Resolves which test assemblies a stored session covers.
/// </summary>
/// <remarks>
/// A session records one test host process, not one test assembly. VSTest batches test projects that
/// share a target framework and architecture into a single host, so a solution-wide
/// <c>dotnet test</c> produces one session holding every assembly's executions. So a session is not
/// asked which assembly it <i>is</i>, but which assemblies it <i>covers</i>: the answer names the
/// session's file and is what retention counts it under, one run of each assembly it covers.
/// </remarks>
internal static class SessionAssemblies
{
    /// <summary>
    /// Returns the distinct test assemblies a session covers.
    /// </summary>
    /// <param name="session">The session to inspect, or <see langword="null"/>.</param>
    /// <returns>
    /// The assembly names in ordinal order, or an empty list when the session names none.
    /// </returns>
    /// <remarks>
    /// Sorted rather than left in execution order so that two runs of the same solution list their
    /// assemblies identically however the host happened to interleave them.
    /// <para>
    /// An empty result is a real answer, not a failure. An execution recorded before identity
    /// generation completed carries no assembly, and a session made up entirely of those cannot be
    /// attributed to anything; it is reported as covering nothing rather than guessed at.
    /// </para>
    /// </remarks>
    public static IReadOnlyList<string> Of(TestSession? session) => Of(session?.Executions);

    /// <summary>
    /// Returns the distinct test assemblies a set of executions covers.
    /// </summary>
    /// <param name="executions">The executions to inspect, or <see langword="null"/>.</param>
    /// <returns>
    /// The assembly names in ordinal order, or an empty list when the executions name none.
    /// </returns>
    /// <remarks>
    /// Sessions carry no assembly list of their own, so this is the one definition of "which
    /// assemblies does this cover". A stored session holds every execution, so it is exact.
    /// </remarks>
    public static IReadOnlyList<string> Of(IReadOnlyCollection<TestExecution>? executions)
    {
        if (executions == null)
            return [];

        var names = new SortedSet<string>(StringComparer.Ordinal);

        foreach (TestExecution execution in executions)
        {
            if (execution.Identity.Assembly is { Length: > 0 } candidate)
                names.Add(candidate);
        }

        return names.Count == 0 ? [] : [.. names];
    }
}
