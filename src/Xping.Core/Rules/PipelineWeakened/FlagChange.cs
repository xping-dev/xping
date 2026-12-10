// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A filter, skip or ignore flag that weakens a command (Spec 086 §5.5).</summary>
/// <param name="Kind">The evidence kind.</param>
/// <param name="Message">What happened, without the full stop.</param>
/// <param name="Data">The flag's evidence data.</param>
internal sealed record FlagChange(string Kind, string Message, IReadOnlyList<(string Key, string Value)> Data)
{
    private static readonly (FlagEffect Effect, string Kind)[] Switches = [(FlagEffect.Skip, "testsSkipped"), (FlagEffect.Ignore, "failuresIgnored")];

    /// <summary>The flags a command has and its base doesn't, and the filters whose value changed.</summary>
    /// <param name="old">The base command.</param>
    /// <param name="new">The head command.</param>
    /// <param name="shown">What messages call the command.</param>
    public static IEnumerable<FlagChange> Between(TestCommand old, TestCommand @new, string shown)
    {
        IReadOnlyList<CommandFlag> oldFilters = PipelinePatterns.FlagsOf(old, FlagEffect.Filter);
        foreach (CommandFlag flag in PipelinePatterns.FlagsOf(@new, FlagEffect.Filter))
        {
            string newValue = Values(flag);
            (string, string)[] data = [("flag", flag.Uses[0].Flag), ("newValue", newValue)];
            if (Named(oldFilters, flag.Name) is not { } before)
            {
                string written = string.Join(' ', flag.Uses.Select(u => u.Written));
                yield return new FlagChange("testFilterAdded", PipelineWeakenedText.FilterAdded(shown, written), data);
            }
            else if (Values(before) is var oldValue && !string.Equals(oldValue, newValue, StringComparison.Ordinal))
            {
                yield return new FlagChange(
                    "testFilterChanged", PipelineWeakenedText.FilterChanged(shown, oldValue, newValue), [.. data, ("oldValue", oldValue)]);
            }
        }

        foreach ((FlagEffect effect, string kind) in Switches)
        {
            IReadOnlyList<CommandFlag> before = PipelinePatterns.FlagsOf(old, effect);
            foreach (CommandFlag flag in PipelinePatterns.FlagsOf(@new, effect).Where(f => Named(before, f.Name) is null))
            {
                FlagUse use = flag.Uses[0];
                string written = use.IsInline || string.Equals(use.Value, "test", StringComparison.Ordinal) ? use.Written : use.Flag;
                string message = effect == FlagEffect.Skip ? PipelineWeakenedText.TestsSkipped(shown, written) : PipelineWeakenedText.FailuresIgnored(shown, written);
                yield return new FlagChange(kind, message, [("flag", written)]);
            }
        }
    }

    private static CommandFlag? Named(IReadOnlyList<CommandFlag> flags, string name) =>
        flags.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.Ordinal));

    private static string Values(CommandFlag flag) =>
        TestCommands.Collapse(string.Join(' ', flag.Uses.Select(u => u.Value)));
}
