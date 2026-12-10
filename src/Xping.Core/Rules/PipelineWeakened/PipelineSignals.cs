// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>Finds the weakenings of pipeline files (Spec 086 §4, §5).</summary>
internal static class PipelineSignals
{
    /// <summary>The signals of every changed pipeline file.</summary>
    /// <param name="changed">The changed files.</param>
    /// <returns>The signals, in an order that doesn't depend on the files'.</returns>
    public static IReadOnlyList<WeakeningSignal> Find(IEnumerable<ChangedFile> changed)
    {
        ArgumentNullException.ThrowIfNull(changed);
        PipelineFile[] files =
        [
            .. changed
                .Where(f => f.Role == FileRole.Pipeline)
                .Select(f => f.File)
                .OrderBy(f => f.Path, StringComparer.Ordinal)
                .ThenBy(f => f.OldPath, StringComparer.Ordinal)
                .SelectMany(Files),
        ];

        List<WeakeningSignal> signals = [];
        foreach (PipelineFile file in files)
        {
            if (Unreadable(file) is { } unreadable)
                signals.Add(unreadable);
            signals.AddRange(Triggers(file));
        }

        foreach (StepPair pair in GateStepPairing.Pair(files))
        {
            if (pair is { HeadFile: { } headFile, Head: { } head })
                signals.AddRange(Compare(pair.Base, headFile, head));
            else
                signals.Add(Removed(pair.BaseFile, pair.Base));
        }

        return signals;
    }

    // §4.1: each side's kind comes from its own path. Two kinds are a deleted and an added file.
    private static IEnumerable<PipelineFile> Files(SourceFilePair file)
    {
        string oldPath = file.OldPath ?? file.Path;
        PipelineKind? oldKind = file.Status == FileChangeStatus.Added ? null : PipelineSide.KindOf(oldPath);
        PipelineKind? newKind = file.Status == FileChangeStatus.Deleted ? null : PipelineSide.KindOf(file.Path);
        PipelineSide? old = oldKind is { } before ? PipelineSide.Of(oldPath, LocationSide.Base, before, file.OldText) : null;
        PipelineSide? @new = newKind is { } after ? PipelineSide.Of(file.Path, LocationSide.Head, after, file.NewText) : null;
        string? renamedTo = file.Status != FileChangeStatus.Deleted && !string.Equals(oldPath, file.Path, StringComparison.Ordinal) ? file.Path : null;

        if (oldKind == newKind || old is null || @new is null)
            return [new PipelineFile(file.Path, renamedTo, old, @new, file.Omitted)];
        return
        [
            new PipelineFile(file.Path, renamedTo, old, null, file.Omitted),
            new PipelineFile(file.Path, renamedTo, null, @new, file.Omitted),
        ];
    }

    // §4.3: a file its provider can't read runs none of the steps it had.
    private static WeakeningSignal? Unreadable(PipelineFile file)
    {
        if (file is not { Base: { IsReadable: true, Steps.Count: > 0 }, Head: { IsReadable: false } head })
            return null;

        string? reason = head.Yaml is not null ? "parseError" : file.Omitted switch
        {
            ContentOmitted.Binary => "binary",
            ContentOmitted.TooLarge => "tooLarge",
            _ => null,
        };
        return reason is null
            ? null
            : Signal("pipelineUnreadable", file, head, head.Yaml?.ErrorLine, PipelineWeakenedText.Unreadable(reason), ("reason", reason));
    }

    // §5.6.
    private static IEnumerable<WeakeningSignal> Triggers(PipelineFile file)
    {
        if (file is not { Base: { IsReadable: true, Steps.Count: > 0 } old, Head: { IsReadable: true } @new })
            return [];

        (string key, IEnumerable<string> events) = old.Kind switch
        {
            PipelineKind.GitHubWorkflow => ("on", old.PullRequestEvents().Except(@new.PullRequestEvents(), StringComparer.Ordinal)),
            PipelineKind.Azure when @new.HasNoPullRequestTrigger && !old.HasNoPullRequestTrigger => ("pr", (IEnumerable<string>)["pr"]),
            _ => (string.Empty, []),
        };

        PipelineSide side = @new.Yaml!.Root?.Entry(key) is null ? old : @new;
        return events.Select(e => Signal(
            "prTriggerRemoved", file, side, side.Yaml!.Root?.Entry(key)?.Line, PipelineWeakenedText.TriggerRemoved(e), ("event", e)));
    }

    private static WeakeningSignal Removed(PipelineFile file, GateStep step) =>
        Signal("testStepRemoved", file, file.Base!, step.Command.Line, PipelineWeakenedText.StepRemoved(step.Command.Text), Of(step, step.Command));

    // §5.5: what the head step has and the base one doesn't.
    private static IEnumerable<WeakeningSignal> Compare(GateStep old, PipelineFile file, GateStep @new)
    {
        PipelineSide head = file.Head!;
        string command = old.Command.Text;
        foreach (StepKey key in @new.Allowed.Where(k => !old.Allowed.Any(o => string.Equals(o.Slot, k.Slot, StringComparison.Ordinal))))
        {
            yield return Signal(
                "failureAllowed", file, head, key.Line, PipelineWeakenedText.FailureAllowed(command, key),
                [.. Of(@new, old.Command), ("key", key.Key), ("value", key.Value)]);
        }

        if (@new.Disabled is { } disabled && old.Disabled is null)
        {
            yield return Signal(
                "testStepDisabled", file, head, disabled.Line, PipelineWeakenedText.StepDisabled(command, disabled),
                [.. Of(@new, old.Command), ("key", disabled.Key), ("value", disabled.Value)]);
        }

        // By runner, then by position among that runner's commands.
        foreach (IGrouping<string, StepCommand> runner in old.Commands.GroupBy(c => c.Command.Runner, StringComparer.Ordinal))
        {
            IEnumerable<StepCommand> heads = @new.Commands.Where(c => string.Equals(c.Command.Runner, runner.Key, StringComparison.Ordinal));
            foreach ((StepCommand before, StepCommand after) in runner.Zip(heads))
            {
                foreach (WeakeningSignal signal in CompareCommands(before, file, @new, after))
                    yield return signal;
            }
        }
    }

    private static IEnumerable<WeakeningSignal> CompareCommands(StepCommand old, PipelineFile file, GateStep step, StepCommand @new)
    {
        PipelineSide head = file.Head!;
        string command = old.Command.Text;
        (string, string)[] common = Of(step, old.Command);

        foreach (Masking mask in @new.Masks.Where(m => !old.Masks.Any(o => string.Equals(o.Construct, m.Construct, StringComparison.Ordinal))))
        {
            yield return Signal(
                "exitCodeMasked", file, head, mask.Line, PipelineWeakenedText.ExitCodeMasked(command, mask.Text), [.. common, ("construct", mask.Construct)]);
        }

        int line = @new.Command.Line;
        foreach (FlagChange change in FlagChange.Between(old.Command, @new.Command, command))
            yield return Signal(change.Kind, file, head, line, change.Message, [.. common, .. change.Data]);

        if (string.Equals(old.Command.Runner, "dotnet", StringComparison.Ordinal))
        {
            string? oldThreshold = PipelinePatterns.Property(old.Command.Arguments, PipelinePatterns.Threshold);
            string? newThreshold = PipelinePatterns.Property(@new.Command.Arguments, PipelinePatterns.Threshold);
            if (PipelinePatterns.IsThresholdLowered(oldThreshold, newThreshold))
            {
                (string, string)[] data = [("setting", PipelinePatterns.Threshold), ("oldValue", oldThreshold!)];
                yield return Signal(
                    "coverageThresholdLowered", file, head, line, PipelineWeakenedText.ThresholdLowered(oldThreshold!, newThreshold),
                    newThreshold is null ? data : [.. data, ("newValue", newThreshold)]);
            }
        }
    }

    private static (string Key, string Value)[] Of(GateStep step, TestCommand command) =>
        [("job", step.Job), ("step", step.Label), ("runner", command.Runner), ("command", command.Text)];

    private static WeakeningSignal Signal(
        string kind, PipelineFile file, PipelineSide side, int? line, string message, params (string Key, string Value)[] data) =>
        WeakeningSignal.At(
            kind, file.Path, file.RenamedTo, side.Path, side.Side, side.Yaml?.Lines ?? [], line, message,
            data.Select(d => (d.Key, EvidenceValue.Of(d.Value))));
}
