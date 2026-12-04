// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.History.Model;
using Xping.History.Projection;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.History.Tests.Projection;

/// <summary>Sessions and options for projection tests.</summary>
internal static class Jobs
{
    public const string Sha = HistoryModels.Sha;
    public const string Fqn = "Acme.Shop.Tests.CartTests.AddsItem";
    public const string Fingerprint = "3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93";

    public static readonly DateTimeOffset JobStart = new(2026, 11, 30, 10, 0, 0, TimeSpan.Zero);

    public static readonly DateTime SessionStart = new(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);

    public static SessionEnvironment Environment(string key = "linux-x64/test", string? jobName = "test", string? leg = null) => new()
    {
        Key = key,
        KeySource = EnvironmentKeySource.Auto,
        RunnerClass = new RunnerClass { Os = RunnerOs.Linux, Arch = RunnerArch.X64 },
        Job = jobName is null && leg is null ? null : new JobIdentity { Name = jobName, MatrixLeg = leg },
        Runner = new RunnerInfo { Type = RunnerType.Hosted, CpuCount = 4 },
    };

    public static RunContext Run(string runId = "12345", string? sha = Sha) => new()
    {
        Provider = CiProvider.GitHub,
        Repository = "acme/shop",
        RunId = runId,
        RunAttempt = 1,
        CommitSha = sha,
        Branch = "main",
    };

    public static TestSession Session(params TestExecution[] executions) => new()
    {
        Producer = SessionProducer.ThisLibrary,
        SessionId = Guid.NewGuid(),
        StartedAt = SessionStart,
        State = TestSessionState.Complete,
        Run = Run(),
        Environment = Environment(),
        Executions = executions,
    };

    public static TestIdentity Identity(string fqn = Fqn) => new()
    {
        Key = "fqn:" + fqn,
        KeyKind = IdentityKeyKind.Fqn,
        FullyQualifiedName = fqn,
    };

    public static TestIdentity Fingerprinted(string fqn = Fqn, string fingerprint = Fingerprint) => new()
    {
        Key = "fp:" + fingerprint,
        KeyKind = IdentityKeyKind.Fingerprint,
        Fingerprint = fingerprint,
        FullyQualifiedName = fqn,
    };

    public static TestExecution Execution(
        TestOutcome outcome,
        int number = 1,
        AttemptOrigin origin = AttemptOrigin.Initial,
        double ms = 10,
        TestIdentity? identity = null,
        string? target = null,
        string? message = null) => new()
        {
            Identity = identity ?? Identity(),
            Target = target,
            Attempt = new Attempt { Number = number, Origin = origin },
            Outcome = outcome,
            Duration = TimeSpan.FromMilliseconds(ms),
            Failure = outcome is TestOutcome.Failed or TestOutcome.Timeout
                ? new Failure { ExceptionType = "System.Exception", Message = message ?? "boom", Signature = HistoryModels.Signature }
                : null,
        };

    public static RunProjectionOptions Options(
        string jobAttempt = "1",
        DateTimeOffset? jobStartedAt = null,
        DateTimeOffset? runStartedAt = null,
        FailureMessages failureMessages = FailureMessages.None,
        int? runAttempt = 1) => new()
        {
            Producer = HistoryModels.Producer,
            Job = new RunJob(jobAttempt, jobStartedAt ?? JobStart, runStartedAt),
            RunAttempt = runAttempt,
            RecordedAt = JobStart.AddMinutes(7),
            FailureMessages = failureMessages,
        };

    /// <summary>The sessions assembled (Spec 023), as <c>record</c> does before it projects.</summary>
    public static TestRun Assemble(IReadOnlyList<TestSession> sessions) =>
        RunAssembler.Assemble([.. sessions.Select(s => new RunInput(s, null))]).Run;

    /// <summary>Projects the one environment the sessions assemble into.</summary>
    public static RunProjectionResult Project(IReadOnlyList<TestSession> sessions, RunProjectionOptions? options = null) =>
        RunProjection.Project(Assert.Single(Assemble(sessions).Environments), options ?? Options());

    public static RunFile ProjectOne(IReadOnlyList<TestSession> sessions, RunProjectionOptions? options = null)
    {
        RunProjectionResult result = Project(sessions, options);
        Assert.True(result.Succeeded, $"Refused: {result.Refusal}");
        return result.File;
    }

    public static RunFile ProjectOne(params TestExecution[] executions) => ProjectOne([Session(executions)]);
}
