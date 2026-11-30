// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Evidence.Tests;

/// <summary>
/// A results format with no session id, timestamps or fingerprints, like most JUnit files: one
/// <c>&lt;fqn&gt;[(&lt;arguments&gt;)] &lt;outcome&gt;</c> per line. A line with no name is a bad
/// execution; a line that is not two words makes the file unreadable.
/// </summary>
internal sealed class FakeLineImporter : IEvidenceImporter
{
    public EvidenceFormat Format => EvidenceFormat.JUnit;

    public bool CanRead(string path, ReadOnlyMemory<byte> head) => path.EndsWith(".lines", StringComparison.Ordinal);

    public async Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken)
    {
        try
        {
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken);
            List<Diagnostic> diagnostics = [];
            var session = new TestSessionBuilder()
                .WithProducer(new SessionProducer("xping-import-fake", "0.0.0"))
                .WithSessionId(SessionIds.Derive(bytes, 0, context))
                .WithState(TestSessionState.Complete);

            string[] lines = Encoding.UTF8.GetString(bytes).Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string[] parts = lines[i].Split(' ');
                if (parts.Length != 2)
                    throw new InvalidDataException($"line {i + 1} is not '<name> <outcome>'.");

                if (parts[0] == "-")
                {
                    diagnostics.Add(ImportDiagnostics.ExecutionSkipped(path, i, "it has no test name.", i + 1));
                    continue;
                }

                if (!Enum.TryParse(parts[1], ignoreCase: true, out TestOutcome outcome) || !Enum.IsDefined(outcome))
                {
                    diagnostics.Add(ImportDiagnostics.ExecutionSkipped(path, i, $"'{parts[1]}' is not an outcome.", i + 1));
                    continue;
                }

                session.AddExecution(new TestExecutionBuilder()
                    .WithIdentity(ResultIdentities.Builder(Name(parts[0]), parts[0], DisplayNameEscaping.None, context.Fingerprints).Build())
                    .WithOutcome(outcome)
                    .WithRepositoryRoot(context.RepositoryRoot)
                    .Build());
            }

            TestSession built = SessionStamping.Stamp(session.Build(), context);
            diagnostics.AddRange(ImportDiagnostics.CaseIdUnsafe(path, session.IdentityNotes));
            if (ImportDiagnostics.TestsWithoutFingerprint(path, [built]) is { } unfingerprinted)
                diagnostics.Add(unfingerprinted);

            return new ImportResult([built], diagnostics);
        }
        catch (Exception e) when (ImportDiagnostics.FromException(path, e) is { } diagnostic)
        {
            return ImportResult.Failed(diagnostic);
        }
    }

    // "Ns.Class.Method(args)" → class "Ns.Class", method "Method(args)", as a TRX gives them.
    private static ResultName Name(string text)
    {
        int open = text.IndexOf('(', StringComparison.Ordinal);
        int dot = text.LastIndexOf('.', open < 0 ? text.Length - 1 : open);
        return dot < 0 ? TestNames.FromResult(null, text) : TestNames.FromResult(text[..dot], text[(dot + 1)..]);
    }
}

/// <summary>Reads Xping session files through <see cref="SessionDocument"/>.</summary>
internal sealed class FakeSessionImporter : IEvidenceImporter
{
    public EvidenceFormat Format => EvidenceFormat.XpingSession;

    public bool CanRead(string path, ReadOnlyMemory<byte> head) => !head.IsEmpty && head.Span[0] == (byte)'{';

    public async Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken)
    {
        try
        {
            SessionReadResult read = SessionDocument.Read(await File.ReadAllTextAsync(path, cancellationToken));
            return new ImportResult([SessionStamping.Stamp(read.Session, context)], ImportDiagnostics.Skipped(path, read));
        }
        catch (Exception e) when (ImportDiagnostics.FromException(path, e) is { } diagnostic)
        {
            return ImportResult.Failed(diagnostic);
        }
    }
}
