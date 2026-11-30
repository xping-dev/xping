// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models.Executions;

namespace Xping.Session.Identity;

/// <summary>
/// The run-level case resolution (Spec 002 §7): one pass over a session's executions that demotes
/// a method whose cases can't be told apart to one method key, and marks executions that share a
/// key no demotion can split as indistinct. <c>TestSessionBuilder.Build()</c> runs it, so every
/// producer applies it alike; sessions read from disk keep their stored keys.
/// </summary>
internal static class CaseResolution
{
    /// <summary>Resolves the executions of one session.</summary>
    /// <param name="executions">The executions, in session order.</param>
    /// <returns>
    /// The executions in the same order, each with <see cref="TestIdentity.CaseIdUnsafe"/> cleared,
    /// and one note per demoted or indistinct method, in order of the method's first execution.
    /// </returns>
    public static (TestExecution[] Executions, IReadOnlyList<IdentityNote> Notes) Resolve(IReadOnlyList<TestExecution> executions)
    {
        TestExecution[] resolved = new TestExecution[executions.Count];
        List<IdentityNote> notes = [];

        IEnumerable<IGrouping<string, int>> methods = Enumerable.Range(0, executions.Count)
            .GroupBy(i => IdentityKeys.MethodKey(executions[i].Identity.Key), StringComparer.Ordinal);

        foreach (IGrouping<string, int> method in methods)
        {
            (IdentityNoteReason Reason, TestIdentity Example)? problem = Problem([.. method.Select(i => executions[i])]);

            foreach (int i in method)
            {
                TestIdentity identity = executions[i].Identity;
                TestIdentity cleared = problem is not { } found
                    ? identity with { CaseIdUnsafe = null }
                    : identity with
                    {
                        Key = method.Key,
                        CaseId = null,
                        CaseIdSource = null,
                        CaseIdUnsafe = null,
                        Indistinct = found.Reason == IdentityNoteReason.Indistinct ? true : identity.Indistinct,
                    };

                resolved[i] = ReferenceEquals(cleared, identity) || cleared == identity
                    ? executions[i]
                    : executions[i] with { Identity = cleared };
            }

            if (problem is { } note)
            {
                notes.Add(new IdentityNote(
                    method.Key,
                    IdentityKeys.RunName(note.Example.FullyQualifiedName, note.Example.ConcreteClass),
                    note.Reason,
                    note.Example.DisplayName));
            }
        }

        return (resolved, notes);
    }

    // What is wrong with one method's cases, and an execution that shows it. Indistinct wins: it is
    // the only outcome that costs the method its history. Then a case's own unsafe reason, then a
    // collision between two cases that printed alike.
    private static (IdentityNoteReason Reason, TestIdentity Example)? Problem(TestExecution[] executions)
    {
        TestIdentity[] identities = [.. executions.Select(e => e.Identity)];
        List<IGrouping<CollisionKey, TestIdentity>> collisions =
        [
            .. executions
                .GroupBy(CollisionKey.Of, e => e.Identity)
                .Where(g => g.Skip(1).Any()),
        ];

        // A collision on a key with no case part can't be fixed by demotion: there is nothing to
        // drop. Cases marked unsafe had an argument list, so demoting them is enough; they don't
        // count, but they don't hide a collision between two bare, safe cases on the same key either.
        foreach (IGrouping<CollisionKey, TestIdentity> collision in collisions)
        {
            TestIdentity[] bare = [.. collision.Where(identity => identity.CaseId is null && identity.CaseIdUnsafe is null)];
            if (bare.Length > 1)
                return (IdentityNoteReason.Indistinct, bare[0]);
        }

        if (Array.Find(identities, identity => identity.CaseIdUnsafe is not null) is { } unsafeCase)
            return (Reason(unsafeCase.CaseIdUnsafe!.Value), unsafeCase);

        return collisions.Count > 0 ? (IdentityNoteReason.Collision, collisions[0].First()) : null;
    }

    private static IdentityNoteReason Reason(CaseIdUnsafeReason reason) => reason switch
    {
        CaseIdUnsafeReason.Truncated => IdentityNoteReason.Truncated,
        CaseIdUnsafeReason.TypeNameOnly => IdentityNoteReason.TypeNameOnly,
        _ => IdentityNoteReason.Unparsable,
    };

    // Two executions collide when they share the full key, the target, the assembly and the
    // attempt: a producer numbers attempts per test, so two first attempts of one key are two cases
    // that printed alike. Target and assembly keep one test run for two targets, or two projects
    // with the same FQN in one file, from colliding.
    private readonly record struct CollisionKey(string Key, string? Target, string? Assembly, int Attempt, AttemptOrigin Origin)
    {
        public static CollisionKey Of(TestExecution execution) =>
            new(execution.Identity.Key, execution.Target, execution.Identity.Assembly, execution.Attempt.Number, execution.Attempt.Origin);
    }
}
