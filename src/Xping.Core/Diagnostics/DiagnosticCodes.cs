// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Diagnostics;

/// <summary>
/// Diagnostic codes. A public contract: documented in <c>docs/reference/diagnostics.md</c>, and a
/// test keeps the two in sync. A code is never reused for a new meaning.
/// </summary>
public static class DiagnosticCodes
{
    /// <summary>No importer can read the file, or the importer called doesn't read its format.</summary>
    public const string InputFormatUnknown = "XPD001";

    /// <summary>Malformed or truncated XML or JSON, or an invalid <c>schemaVersion</c>.</summary>
    public const string InputUnreadable = "XPD002";

    /// <summary>The file's major schema version is not the one this Xping reads.</summary>
    public const string SchemaVersionUnsupported = "XPD003";

    /// <summary>One execution is unusable; the rest of the file is read.</summary>
    public const string ExecutionSkipped = "XPD004";

    /// <summary>
    /// Once per imported file: tests without a fingerprint, keyed by name (Spec 002 §9).
    /// </summary>
    public const string TestsWithoutFingerprint = "XPD005";

    /// <summary>
    /// A method whose cases can't be told apart was demoted to one key, or marked indistinct
    /// (Spec 002 §7, §9).
    /// </summary>
    public const string CaseIdUnsafe = "XPD006";

    /// <summary>A test's fingerprint markers disagree (Spec 002 §6.2, §9).</summary>
    public const string FingerprintConflict = "XPD007";

    /// <summary>
    /// One side of a test file wasn't analyzed; its tests get no findings (Spec 003 §3.1, §8).
    /// </summary>
    public const string FileNotAnalyzed = "XPD008";

    /// <summary>
    /// An error in <c>.xping.yml</c> (Spec 005 §8), one diagnostic per error; or a bad command-line
    /// value (<c>--history-ref</c>, <c>--retain-days</c>, <c>--results</c>, <c>--env</c>), exit 64.
    /// </summary>
    public const string ConfigInvalid = "XPD009";

    /// <summary>
    /// A key unknown to this Xping in a <c>.xping.yml</c> of a newer minor; ignored (Spec 005 §5).
    /// </summary>
    public const string ConfigKeyIgnored = "XPD010";

    /// <summary>A nested or misnamed config file, which is never read (Spec 005 §3).</summary>
    public const string ConfigFileIgnored = "XPD011";

    /// <summary>
    /// The base side's <c>.xping.yml</c> is invalid; the defaults are used for that side
    /// (Spec 005 §10). One per error the base file has.
    /// </summary>
    public const string BaseConfigUnusable = "XPD012";

    /// <summary>
    /// A history file is invalid (Spec 006 §9.3): too large, not JSON, against the schema or breaking
    /// an invariant. Names the path. The check goes on without that history.
    /// </summary>
    public const string HistoryFileInvalid = "XPD013";

    /// <summary>
    /// A history file is of a newer major (Spec 006 §4): the whole history is unavailable. Reported
    /// once; the check goes on without history.
    /// </summary>
    public const string HistoryVersionUnsupported = "XPD014";

    /// <summary>
    /// A check result file can't be read (Spec 007 §9): too large, too deep, not JSON, not an
    /// object, or of another major. No result.
    /// </summary>
    public const string CheckResultUnreadable = "XPD015";

    /// <summary>
    /// Part of a check result file was unusable and skipped (Spec 007 §9): a finding, a location, a
    /// span or a value. The rest is read.
    /// </summary>
    public const string CheckResultPartSkipped = "XPD016";

    /// <summary>The repository to check couldn't be located (Spec 007 §7).</summary>
    public const string WorkspaceUnavailable = "XPD017";

    /// <summary>
    /// <c>check</c> failed unexpectedly (Spec 007 §7): the exception type and message, scrubbed, no
    /// stack trace.
    /// </summary>
    public const string InternalError = "XPD018";

    /// <summary>
    /// Several CI providers are active and <c>--provider</c> is <c>auto</c> (Spec 008 §8). Names them.
    /// Exit 2.
    /// </summary>
    public const string ProviderAmbiguous = "XPD019";

    /// <summary>
    /// A CI provider value was missing or malformed, or the event file unreadable (Spec 008 §11).
    /// Lists the variables, never their values. One per command.
    /// </summary>
    public const string ProviderContextIncomplete = "XPD020";

    /// <summary>
    /// A provider API lookup left a field unknown (Spec 008 §6): the field, the HTTP status and the
    /// permission it needs. Never a token or a response body.
    /// </summary>
    public const string ProviderLookupFailed = "XPD021";

    /// <summary>
    /// Changed files listed without what a stage needs (Spec 011 §11): paths that can't be a repo
    /// path, production files past the file cap. One per command, with counts and up to five paths
    /// per reason.
    /// </summary>
    public const string ChangedFilesSkipped = "XPD022";

    /// <summary><c>HEAD</c> isn't the commit the provider says it checked out (Spec 011 §4.4).</summary>
    public const string HeadMismatch = "XPD023";

    /// <summary>The base of the change can't be found, or git failed (Spec 011 §3, §4). Exit 2.</summary>
    public const string DiffBaseNotFound = "XPD024";

    /// <summary>Git skipped rename detection; renamed files read as deleted and added (Spec 011 §5).</summary>
    public const string RenameDetectionSkipped = "XPD025";

    /// <summary>
    /// A changed test's fingerprint attribute has no plain string literal as its first argument
    /// (Spec 012 §6.1). The test counts as unfingerprinted.
    /// </summary>
    public const string FingerprintNotLiteral = "XPD026";

    /// <summary>
    /// The identity scan skipped test files or couldn't parse them (Spec 012 §9.6). One per scan,
    /// with counts and up to five paths per reason. Their tests stay FQN-keyed.
    /// </summary>
    public const string IdentityScanIncomplete = "XPD027";

    /// <summary>
    /// One language had more candidate test pairs than the matcher's cap (Spec 017 §8). No test of
    /// that language gets a change, so no diff rule reports on it.
    /// </summary>
    public const string TestPairingLimited = "XPD028";

    /// <summary>
    /// A required input of one or more rules is missing, so they didn't run (Spec 018 §3.3). One per
    /// input; names the input and the rules.
    /// </summary>
    public const string RuleSkipped = "XPD029";

    /// <summary>
    /// A rule threw or returned malformed findings (Spec 018 §3.4, §3.5). Names the rule and the
    /// exception's type or the first problem, never the exception's message. Its findings are left out.
    /// </summary>
    public const string RuleFailed = "XPD030";

    /// <summary>
    /// The declared-type reader threw on a production file (Spec 018 §5.2). Names the file and the
    /// exception's type. The class-under-test flag of tests in its language may be unknown.
    /// </summary>
    public const string DeclaredTypesFailed = "XPD031";

    /// <summary>
    /// An <c>xping:ignore</c> comment without a reason, naming a rule ID the catalog doesn't know, or
    /// naming a rule inline comments can't reach (Spec 019 §6.5). Names the first problem; located at
    /// the comment. The check goes on.
    /// </summary>
    public const string InlineSuppressionIgnored = "XPD032";

    /// <summary>
    /// A file in a session store or a capture group can't be read (Spec 080 §6.4), a stored file's name
    /// has no readable time, or the sessions directory can't be listed (Spec 022 §7). Names the file or directory and the reason. A file is
    /// skipped and the rest of the store is read; a directory that can't be listed gives no sessions.
    /// </summary>
    public const string StoredSessionUnreadable = "XPD033";

    /// <summary>
    /// CI mode, once per store or capture folder: sessions or groups not from this run, or superseded by a newer attempt, were
    /// not read (Spec 022 §7.1, Spec 080 §6.2). Counts per reason; points to <c>--results</c>.
    /// </summary>
    public const string StoredSessionsNotSelected = "XPD034";

    /// <summary>
    /// CI mode, once per store or capture folder: nothing in it records this run, so the latest
    /// sessions or groups without a <c>run</c> were read by time (Spec 022 §7.1, Spec 080 §6.2).
    /// </summary>
    public const string StoredSessionsSelectedByTime = "XPD035";

    /// <summary>
    /// A result glob or config pattern matched no file (Spec 023 §4.2). Names the pattern and the
    /// directory it was matched in.
    /// </summary>
    public const string ResultPatternMatchedNothing = "XPD036";

    /// <summary>
    /// Once per pattern: files a glob or a directory walk found that no importer reads were skipped
    /// (Spec 023 §4.3). Count and the first five paths.
    /// </summary>
    public const string ResultFilesNotRecognized = "XPD037";

    /// <summary>
    /// Once per environment: tests reported by two sessions in the same slot that may be two tests or
    /// two jobs (Spec 023 §5.5). They keep no history for this run. Count, the first five tests and
    /// their files; points to <c>--env</c>.
    /// </summary>
    public const string ResultsIndistinct = "XPD038";

    /// <summary>
    /// Once per partial session: the run stopped early, so some tests may be missing (Spec 023 §5.7).
    /// Names the file.
    /// </summary>
    public const string RunPartial = "XPD039";

    /// <summary>
    /// Once per environment: executions reported by more than one file were read once (Spec 023 §5.4).
    /// Count and the files.
    /// </summary>
    public const string ResultsReportedTwice = "XPD040";

    /// <summary>
    /// A file a glob or a directory walk found can't be read, or a walked file can't be imported
    /// (Spec 023 §4.3). Names the file and the reason; the rest is read.
    /// </summary>
    public const string ResultFileSkipped = "XPD041";

    /// <summary>
    /// History couldn't be read (Spec 026 §9): no remote, the fetch failed (network, auth, timeout),
    /// the tree or a read too large, or a blob missing from a local clone. Names the URL (never a
    /// secret) and the reason, with a hint. The command goes on without history.
    /// </summary>
    public const string HistoryUnavailable = "XPD042";

    /// <summary>
    /// <c>history.ref</c> equals the default branch or the branch being built (Spec 026 §3.2).
    /// Exit 2.
    /// </summary>
    public const string HistoryRefRefused = "XPD043";

    /// <summary>
    /// The history server ignored <c>--filter=blob:none</c> or refused blobs by ID (Spec 026 §5.2):
    /// the read downloads the whole tip. Hints at a shorter <c>history.retainDays</c>.
    /// </summary>
    public const string HistoryPartialCloneUnsupported = "XPD044";

    /// <summary>
    /// <c>analyze</c>'s manifest can't be used (Spec 027 §4): missing, unreadable, too large, not
    /// UTF-8, or a line that breaks a rule. One per problem, with its line; nothing runs. Exit 2.
    /// </summary>
    public const string BatchManifestInvalid = "XPD045";

    /// <summary>
    /// An output file or directory can't be written (Spec 027 §11, Spec 007 §11), such as a bad
    /// <c>check --output</c> path. Names the path and the OS error. Exit 2.
    /// </summary>
    public const string OutputUnwritable = "XPD046";

    /// <summary>
    /// <c>analyze</c> was pointed at a partial clone (Spec 027 §5.1), which older git would fill by
    /// fetching from its remote. Names the repo as the tuple wrote it. That tuple's input error.
    /// </summary>
    public const string PartialCloneRefused = "XPD047";

    /// <summary>
    /// <c>capture</c> can't re-run any failed test (Spec 081 §8): the command isn't a test runner it
    /// can re-run, or <c>capture.rerunCommand</c> has an error (one per error). The exit code stays
    /// the test command's.
    /// </summary>
    public const string RerunUnavailable = "XPD048";

    /// <summary>
    /// <c>capture</c> can't re-run some of the failed tests (Spec 081 §8). Gives the count by reason
    /// and the first five keys. The exit code stays the test command's.
    /// </summary>
    public const string RerunTestsSkipped = "XPD049";

    /// <summary>
    /// The PR comment couldn't be posted (Spec 035 §9.4). Names the step, the HTTP status and, for
    /// 401/403, the permission the token needs; never the token or a response body. The exit code
    /// doesn't change.
    /// </summary>
    public const string CommentNotPosted = "XPD050";

    /// <summary>
    /// The CI summary couldn't be written (Spec 036 §9): the provider's variable is missing or not
    /// usable, or the file couldn't be written. Names the variable, or the path and the OS error.
    /// The exit code doesn't change.
    /// </summary>
    public const string SummaryNotWritten = "XPD051";

    /// <summary>
    /// <c>record --sarif</c> couldn't write the empty SARIF baseline (Spec 037 §10). Names the path
    /// and the OS error. The exit code doesn't change.
    /// </summary>
    public const string SarifBaselineNotWritten = "XPD052";

    /// <summary>
    /// A capability <c>check</c> uses isn't available for a reason the user should know (Spec 038
    /// §5.2): no PR comment (no token, a fork, an unsupported repository host), or the PR text or
    /// default branch not read from the provider API. One per capability. The exit code doesn't change.
    /// </summary>
    public const string CapabilityUnavailable = "XPD053";

    /// <summary>
    /// <c>check --local</c>: a changed test or production file was modified after the results it is
    /// compared with ended (Spec 039 §6). Names the newest stale file, the count of other stale
    /// files, and that file's compared time. The exit code doesn't change.
    /// </summary>
    public const string ResultsPredateChanges = "XPD054";

    /// <summary>
    /// <c>check --local</c> found no local copy of the history branch (Spec 039 §4.5): verdicts use
    /// the diff only. Gives the full-refspec fetch command that makes one.
    /// </summary>
    public const string LocalHistoryMissing = "XPD055";

    /// <summary>
    /// <c>record</c>, <c>compact</c> or <c>backfill</c> can't write history from this run (Spec 040 §5, Spec 041 §5, Spec 052 §4): no
    /// CI context, not a default-branch run, no writer credential, no history remote, a projection
    /// refused, a newer, missing or damaged history, a file over 64 MiB, or a setup failure from the
    /// store (rejected credential, protected ref, a branch that isn't history). The message names the
    /// command. Exit 2.
    /// </summary>
    public const string HistoryWriteRefused = "XPD056";

    /// <summary>
    /// A run file's path is already in history; nothing was written for it (Spec 040 §4.8). Names the
    /// path and the causes; hints at <c>--env</c> when that can change the name.
    /// </summary>
    public const string RunAlreadyRecorded = "XPD057";

    /// <summary>
    /// <c>record</c> found nothing to record (Spec 040 §4.5, §4.7): no result files, only other jobs'
    /// results, or no test with an outcome for this run attempt. The exit code doesn't change.
    /// </summary>
    public const string NothingRecorded = "XPD058";

    /// <summary>
    /// The history store gave up on a transient failure (Spec 040 §6.2, Spec 041 §6.3): unreachable,
    /// timed out, or every push lost the race. For <c>record</c>, this run, or the files of the failed
    /// call, is not in history; for <c>compact</c>, the compaction is not written and the next one
    /// retries. The exit code doesn't change.
    /// </summary>
    public const string HistoryNotWritten = "XPD059";

    /// <summary>
    /// Without <c>--fan-in</c>, <c>record</c> left out results of other jobs (Spec 040 §4.5, §7.1).
    /// Gives their count and job names; hints at <c>--fan-in</c> and <c>--results</c>.
    /// </summary>
    public const string OtherJobsNotRecorded = "XPD060";

    /// <summary>
    /// History couldn't be verified, or failed verification (Spec 084 §5, Spec 041 §10). Shared by
    /// <c>history verify</c>, <c>history repair</c> and <c>compact</c>; the message names the ref:
    /// outside CI, no history remote, the full fetch failed, or a newer Xping wrote it (exit 2); or it
    /// failed verification, naming the last good commit (exit 4).
    /// </summary>
    public const string HistoryNotVerified = "XPD061";

    /// <summary>
    /// <c>fingerprint add</c> left a file with tests to mark unchanged (Spec 042 §10.2):
    /// <c>encoding</c> (its text doesn't encode back to its bytes), <c>readOnly</c>, or
    /// <c>changed</c> (it changed on disk between reading and writing). Names the file and the
    /// reason. Its tests count as not added.
    /// </summary>
    public const string FileNotRewritten = "XPD062";

    /// <summary>
    /// <c>fingerprint add</c> gives a project comment markers although an attribute was asked for or
    /// expected (Spec 042 §10.2): with <c>--attribute</c>, <c>noProject</c>, <c>notSdkStyle</c>,
    /// <c>noDefaultCompileItems</c> or <c>typeExists</c>; always, <c>several</c>. Names the project
    /// file and the reason.
    /// </summary>
    public const string FingerprintAttributeUnavailable = "XPD063";

    /// <summary>
    /// The first run of <c>capture</c> wrote no result file it could read (Spec 080 §4.3). Names the
    /// patterns or the store. The exit code stays the test command's.
    /// </summary>
    public const string CaptureNoResults = "XPD067";

    /// <summary>
    /// Something <c>capture</c> does around the test command failed (Spec 080 §8): config, git,
    /// context, moving result files, writing the group. The exit code stays the test command's.
    /// </summary>
    public const string CaptureFailed = "XPD068";

    /// <summary>
    /// Once per <c>capture</c>: failed tests without a re-run, counts by reason and the first five
    /// keys (Spec 080 §5.2 <c>notReRun</c>).
    /// </summary>
    public const string TestsNotReRun = "XPD069";

    /// <summary>
    /// In CI with no <c>--results</c>, this run's capture groups were read and config <c>results</c>
    /// or the session store was not (Spec 080 §6.3). Names what was not read.
    /// </summary>
    public const string ResultsFromCaptureOnly = "XPD070";

    /// <summary>
    /// <c>stats</c> has no usable history (Spec 083 §4.2, §4.3): no local copy of the history ref
    /// (with the fetch command), a ref that isn't Xping history (no <c>meta.json</c>), or a history it
    /// can't read (after XPD042, XPD013 or XPD014). No totals are printed. Exit 2.
    /// </summary>
    public const string StatsHistoryUnavailable = "XPD071";

    /// <summary>
    /// <c>record</c> couldn't analyze the change it records (Spec 083 §5.2): HEAD is not the run's
    /// commit, the first parent can't be fetched or read, or the change stage failed. The run is
    /// recorded; the change isn't counted. The exit code doesn't change.
    /// </summary>
    public const string ChangeNotAnalyzed = "XPD072";

    /// <summary>
    /// History verification found a commit that breaks the history's rules, or an invalid file at
    /// the verified commit (Spec 084 §7.2). One per mismatch, naming the commit, the path and what is
    /// wrong; capped at 10 per commit and 100 in total unless <c>--verbose</c>.
    /// </summary>
    public const string HistoryMismatch = "XPD073";

    /// <summary>
    /// <c>history repair</c> couldn't write the rollback (Spec 084 §6): no good commit to roll back to
    /// (exit 4), or the fetch or push failed, every push lost the race, or the ref was deleted while
    /// it ran (exit 2). Names the ref and the reason.
    /// </summary>
    public const string HistoryNotRepaired = "XPD074";

    /// <summary>
    /// <c>backfill</c> can't read past runs (Spec 052 §4.4, §5.3): no source for the provider yet, no
    /// provider token, an unsupported repository, a source option for another provider, or the
    /// provider refused the token. Exit 2.
    /// </summary>
    public const string BackfillUnavailable = "XPD079";

    /// <summary>
    /// <c>backfill</c> skipped runs for a reason (Spec 052 §4.7, §4.8): invalid, fetch failed, import
    /// failed, projection refused, too large. One per backfill: counts per reason and the first 20 run
    /// ids. The next backfill tries them again.
    /// </summary>
    public const string RunsNotBackfilled = "XPD080";

    /// <summary>
    /// <c>backfill</c> stopped early (Spec 052 §5.3): a rate limit, an unreachable provider or a lost
    /// push. Names the cause and says to run it again. Exit 0.
    /// </summary>
    public const string BackfillStopped = "XPD081";

    /// <summary>
    /// The history is already compacted, so backfilled runs fold as late runs (Spec 052 §4.5).
    /// </summary>
    public const string BackfillIntoCompactedHistory = "XPD082";

    /// <summary>
    /// <c>backfill</c> wrote run files with an environment key the provider's API couldn't fully
    /// rebuild (Spec 052 §6). One per backfill, with the count.
    /// </summary>
    public const string BackfillKeyApproximate = "XPD083";

    /// <summary>Returns the severity a code is always reported with.</summary>
    /// <param name="code">A code from this class.</param>
    /// <returns>Its severity.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The code is not defined here.</exception>
    public static DiagnosticSeverity SeverityOf(string code) => code switch
    {
        InputFormatUnknown or InputUnreadable or SchemaVersionUnsupported or ConfigInvalid
            or CheckResultUnreadable or WorkspaceUnavailable or InternalError or OutputUnwritable
            or BatchManifestInvalid or PartialCloneRefused or HistoryRefRefused
            or ProviderAmbiguous or DiffBaseNotFound or HistoryWriteRefused or HistoryNotVerified or HistoryMismatch
            or HistoryNotRepaired or BackfillUnavailable or StatsHistoryUnavailable => DiagnosticSeverity.Error,
        ExecutionSkipped or CaseIdUnsafe or FingerprintConflict or FileNotAnalyzed
            or ConfigKeyIgnored or ConfigFileIgnored or BaseConfigUnusable
            or HistoryFileInvalid or HistoryVersionUnsupported or CheckResultPartSkipped
            or ProviderContextIncomplete or ProviderLookupFailed
            or ChangedFilesSkipped or HeadMismatch or RenameDetectionSkipped
            or FingerprintNotLiteral or TestPairingLimited or RuleFailed
            or DeclaredTypesFailed or InlineSuppressionIgnored or StoredSessionUnreadable or StoredSessionsNotSelected
            or StoredSessionsSelectedByTime or ResultPatternMatchedNothing or ResultsIndistinct or RunPartial
            or ResultFileSkipped or HistoryUnavailable or CommentNotPosted or SummaryNotWritten
            or SarifBaselineNotWritten or FileNotRewritten or FingerprintAttributeUnavailable
            or ResultsPredateChanges or RunAlreadyRecorded or NothingRecorded or HistoryNotWritten
            or OtherJobsNotRecorded or ChangeNotAnalyzed or RunsNotBackfilled or BackfillStopped or BackfillKeyApproximate
            or RerunUnavailable or CaptureNoResults or CaptureFailed => DiagnosticSeverity.Warning,
        TestsWithoutFingerprint or IdentityScanIncomplete or RuleSkipped
            or ResultFilesNotRecognized or ResultsReportedTwice or HistoryPartialCloneUnsupported
            or CapabilityUnavailable or LocalHistoryMissing or BackfillIntoCompactedHistory
            or RerunTestsSkipped or TestsNotReRun or ResultsFromCaptureOnly => DiagnosticSeverity.Info,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not a diagnostic code."),
    };

    /// <summary>Builds a diagnostic with the code's own severity.</summary>
    /// <param name="code">A code from this class.</param>
    /// <param name="message">What happened, for a person.</param>
    /// <param name="file">The input it is about, when there is one.</param>
    /// <param name="line">The line in <paramref name="file"/>, when known.</param>
    /// <param name="column">The column on <paramref name="line"/>, when known.</param>
    /// <returns>The diagnostic.</returns>
    public static Diagnostic Create(
        string code, string message, string? file = null, int? line = null, int? column = null) =>
        new(code, SeverityOf(code), message, file, line, column);
}
