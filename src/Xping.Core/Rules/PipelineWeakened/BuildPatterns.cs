// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Xml.Linq;
using Xping.Core.Findings;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>The patterns of MSBuild files (Spec 086 §7.1).</summary>
internal static class BuildPatterns
{
    /// <summary>The property that makes a project a test project.</summary>
    public const string IsTestProject = "IsTestProject";

    /// <summary>The property <c>dotnet test</c> reads a filter from.</summary>
    public const string VsTestFilter = "VSTestTestCaseFilter";

    /// <summary>The property Microsoft.Testing.Platform reads its command line from.</summary>
    public const string PlatformArguments = "TestingPlatformCommandLineArguments";

    /// <summary>The signals of an MSBuild file.</summary>
    /// <param name="file">The file.</param>
    public static IEnumerable<WeakeningSignal> MSBuild(SettingsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);

        // §4.2: a new project weakens nothing that ran before, and a deleted one's tests are XP003's.
        if ((file.Base is null || file.Head is null) && SettingsFile.IsProject((file.Head ?? file.Base)!.Path))
            return [];
        if (Properties(file.Base) is not { } old || Properties(file.Head) is not { } @new)
            return [];

        return
        [
            .. Disabled(file, old, @new),
            .. Threshold(file, Last(old, PipelinePatterns.Threshold), Last(@new, PipelinePatterns.Threshold)),
            .. SettingsSignals.Filter(file, VsTestFilter, Last(old, VsTestFilter), Last(@new, VsTestFilter)),
            .. Arguments(file, All(old, PlatformArguments), All(@new, PlatformArguments)),
        ];
    }

    private static IEnumerable<WeakeningSignal> Disabled(
        SettingsFile file, Dictionary<string, List<SettingValue>> old, Dictionary<string, List<SettingValue>> @new)
    {
        if (False(old) is null && False(@new) is { } value)
        {
            yield return file.Signal(
                "testProjectDisabled", file.Head!, value.Line, PipelineWeakenedText.ProjectDisabled(value.Text),
                ("setting", EvidenceValue.Of(IsTestProject)), ("newValue", EvidenceValue.Of(value.Text)));
        }

        static SettingValue? False(Dictionary<string, List<SettingValue>> properties) =>
            properties.GetValueOrDefault(IsTestProject)?.Find(v => string.Equals(v.Text, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<WeakeningSignal> Threshold(SettingsFile file, SettingValue? old, SettingValue? @new)
    {
        if (old is null || !PipelinePatterns.IsThresholdLowered(old.Text, @new?.Text))
            yield break;

        (string, EvidenceValue)[] data = [("setting", EvidenceValue.Of(PipelinePatterns.Threshold)), ("oldValue", EvidenceValue.Of(old.Text))];
        string message = PipelineWeakenedText.ThresholdLowered(old.Text, @new?.Text);
        if (@new is null)
            yield return file.Signal("coverageThresholdLowered", file.Base!, old.Line, message, data);
        else
            yield return file.Signal("coverageThresholdLowered", file.Head!, @new.Line, message, [.. data, ("newValue", EvidenceValue.Of(@new.Text))]);
    }

    // The words of every definition are flags of the command `dotnet test` runs: a definition
    // usually appends to the earlier ones (`$(TestingPlatformCommandLineArguments) --coverage`).
    private static IEnumerable<WeakeningSignal> Arguments(SettingsFile file, List<SettingValue> old, List<SettingValue> @new)
    {
        return FlagChange.Between(Command(old), Command(@new), PlatformArguments).Select(c => file.Signal(
            c.Kind, file.Head!, LineOf(c), c.Message,
            [("setting", EvidenceValue.Of(PlatformArguments)), .. c.Data.Select(d => (d.Key, EvidenceValue.Of(d.Value)))]));

        static TestCommand Command(IEnumerable<SettingValue> values) =>
            new("dotnet", string.Empty, [.. values.SelectMany(v => TestCommands.WordsOf(v.Text))], 1);

        // The definition that sets the flag: one base doesn't have, when there is one.
        int LineOf(FlagChange change)
        {
            string flag = change.Data.First(d => string.Equals(d.Key, "flag", StringComparison.Ordinal)).Value;
            List<SettingValue> setters = @new.FindAll(v => Enum.GetValues<FlagEffect>()
                .SelectMany(e => PipelinePatterns.FlagsOf(Command([v]), e))
                .SelectMany(f => f.Uses)
                .Any(u => string.Equals(u.Flag, flag, StringComparison.Ordinal) || string.Equals(u.Written, flag, StringComparison.Ordinal)));
            return (setters.Find(v => !old.Exists(o => string.Equals(o.Text, v.Text, StringComparison.Ordinal)))
                ?? setters.FirstOrDefault()
                ?? @new[^1]).Line;
        }
    }

    // Every property group's, whatever its condition, in document order.
    private static Dictionary<string, List<SettingValue>>? Properties(SettingsSide? side)
    {
        Dictionary<string, List<SettingValue>> properties = new(StringComparer.OrdinalIgnoreCase);
        if (side is null)
            return properties;
        if (XmlTree.Read(side.Text!) is not { } root)
            return null;

        foreach (XElement property in new[] { root }.Named("Project").Descendants().Named("PropertyGroup").Elements())
        {
            string name = property.Name.LocalName;
            if (!properties.TryGetValue(name, out List<SettingValue>? values))
                properties[name] = values = [];
            values.Add(XmlTree.ValueOf(property));
        }

        return properties;
    }

    // As MSBuild evaluates: the last one wins, and an empty one is none.
    private static SettingValue? Last(Dictionary<string, List<SettingValue>> properties, string name) =>
        properties.GetValueOrDefault(name)?[^1] is { Text.Length: > 0 } value ? value : null;

    private static List<SettingValue> All(Dictionary<string, List<SettingValue>> properties, string name) =>
        properties.GetValueOrDefault(name) ?? [];
}
