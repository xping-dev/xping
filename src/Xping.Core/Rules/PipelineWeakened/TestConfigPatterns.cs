// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Xml.Linq;
using Xping.Core.Findings;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>§6's tables as data, and what reads them (Spec 086 §6).</summary>
internal static class TestConfigPatterns
{
    /// <summary>The xUnit switch that fails a run on a skipped test.</summary>
    public const string FailSkips = "failSkips";

    /// <summary>The runsettings elements that choose which tests run.</summary>
    public static IReadOnlyList<(string Section, string Name)> Filters { get; } = [("RunConfiguration", "TestCaseFilter"), ("NUnit", "Where")];

    /// <summary>The runsettings elements that limit how long tests run.</summary>
    public static IReadOnlyList<(string Section, string Name)> Timeouts { get; } =
        [("RunConfiguration", "TestSessionTimeout"), ("MSTest", "TestTimeout"), ("NUnit", "DefaultTimeout")];

    /// <summary>The runsettings elements that fail a run, with what they are when absent.</summary>
    public static IReadOnlyList<(string Section, string Name, bool WhenAbsent)> FailureSwitches { get; } =
    [
        ("RunConfiguration", "TreatNoTestsAsError", false),
        ("MSTest", "MapInconclusiveToFailed", false),
        ("MSTest", "MapNotRunnableToFailed", true),
    ];

    /// <summary>The signals of a runsettings file (§6.1).</summary>
    /// <param name="file">The file.</param>
    public static IEnumerable<WeakeningSignal> RunSettings(SettingsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Xml(file.Base) is not { } old || Xml(file.Head) is not { } @new)
            return [];

        return
        [
            .. Filters.SelectMany(f => SettingsSignals.Filter(file, f.Name, Element(old, f.Section, f.Name), Element(@new, f.Section, f.Name))),
            .. Timeouts.SelectMany(t => Timeout(file, t.Name, Element(old, t.Section, t.Name), Element(@new, t.Section, t.Name))),
            .. FailureSwitches.SelectMany(s => FailureSwitch(file, s.Name, Element(old, s.Section, s.Name), Element(@new, s.Section, s.Name), s.WhenAbsent)),
        ];
    }

    /// <summary>The signals of <c>xunit.runner.json</c> (§6.2).</summary>
    /// <param name="file">The file.</param>
    public static IEnumerable<WeakeningSignal> XunitRunner(SettingsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Json(file.Base) is not { } old || Json(file.Head) is not { } @new)
            return [];

        JsonItem? before = old.Properties.GetValueOrDefault(FailSkips);
        JsonItem? after = @new.Properties.GetValueOrDefault(FailSkips);
        if (before?.Kind != JsonTokenType.True || after?.Kind == JsonTokenType.True)
            return [];
        string? value = after?.Kind == JsonTokenType.False ? "false" : after?.Text;
        return [NotTrue(file, FailSkips, before.Line, after?.Line, value)];
    }

    /// <summary>The signals of <c>testconfig.json</c> (§6.3).</summary>
    /// <param name="file">The file.</param>
    public static IEnumerable<WeakeningSignal> TestingPlatform(SettingsFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (Json(file.Base) is not { } old || Json(file.Head) is not { } @new)
            return [];

        Dictionary<string, SettingValue> before = new(StringComparer.Ordinal);
        Dictionary<string, SettingValue> after = new(StringComparer.Ordinal);
        JsonTimeouts(old, string.Empty, inTimeout: false, before);
        JsonTimeouts(@new, string.Empty, inTimeout: false, after);
        return [.. before.SelectMany(t => Timeout(file, t.Key, t.Value, after.GetValueOrDefault(t.Key)))];
    }

    // An absent side is an empty file (§4.2); null for one that doesn't parse.
    private static XElement? Xml(SettingsSide? side) => side is null ? new XElement("RunSettings") : XmlTree.Read(side.Text!);

    private static JsonItem? Json(SettingsSide? side) =>
        side is null ? new JsonItem(JsonTokenType.StartObject, null, 1) : JsonTree.Read(side.Text!);

    private static SettingValue? Element(XElement root, string section, string name)
    {
        XElement? element = new[] { root }.Named("RunSettings").Elements().Named(section).Elements().Named(name).LastOrDefault();
        return element is null ? null : XmlTree.ValueOf(element);
    }

    // Never deeper than JsonTree reads. A value that isn't a number is kept too: it isn't a missing one.
    private static void JsonTimeouts(JsonItem item, string path, bool inTimeout, Dictionary<string, SettingValue> found)
    {
        foreach ((string name, JsonItem value) in item.Properties)
        {
            string at = path.Length == 0 ? name : $"{path}.{name}";
            if (inTimeout || name.EndsWith("timeout", StringComparison.OrdinalIgnoreCase))
                found[at] = new SettingValue(value.Kind == JsonTokenType.Number ? value.Text! : string.Empty, value.Line);
            JsonTimeouts(value, at, string.Equals(name, "timeout", StringComparison.OrdinalIgnoreCase), found);
        }

        for (int i = 0; i < item.Items.Count; i++)
            JsonTimeouts(item.Items[i], string.Create(CultureInfo.InvariantCulture, $"{path}[{i}]"), inTimeout: false, found);
    }

    // Only a limit on base can be loosened; 0 or less is none.
    private static IEnumerable<WeakeningSignal> Timeout(SettingsFile file, string setting, SettingValue? old, SettingValue? @new)
    {
        if (old is null || Integer(old) is not { } before || before <= 0)
            yield break;

        (string, EvidenceValue)[] data = [("setting", EvidenceValue.Of(setting)), ("oldValue", EvidenceValue.Of(before))];
        if (@new is null)
        {
            yield return file.Signal(
                "testTimeoutLoosened", file.Base!, old.Line, PipelineWeakenedText.TimeoutLoosened(setting, before, null), data);
        }
        else if (Integer(@new) is { } after && (after <= 0 || after > before))
        {
            yield return file.Signal(
                "testTimeoutLoosened", file.Head!, @new.Line, PipelineWeakenedText.TimeoutLoosened(setting, before, after > 0 ? after : null),
                [.. data, ("newValue", EvidenceValue.Of(after))]);
        }
    }

    private static long? Integer(SettingValue value) =>
        long.TryParse(value.Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number) ? number : null;

    private static IEnumerable<WeakeningSignal> FailureSwitch(
        SettingsFile file, string setting, SettingValue? old, SettingValue? @new, bool whenAbsent)
    {
        if (IsOn(old, whenAbsent) && !IsOn(@new, whenAbsent))
            yield return NotTrue(file, setting, old?.Line, @new?.Line, @new?.Text);
    }

    private static bool IsOn(SettingValue? value, bool whenAbsent) =>
        value is not null && bool.TryParse(value.Text, out bool written) ? written : whenAbsent;

    private static WeakeningSignal NotTrue(SettingsFile file, string setting, int? oldLine, int? newLine, string? newValue)
    {
        List<(string, EvidenceValue)> data = [("setting", EvidenceValue.Of(setting)), ("oldValue", EvidenceValue.Of("true"))];
        if (newValue is not null)
            data.Add(("newValue", EvidenceValue.Of(newValue)));
        return file.Signal(
            "failuresIgnored", newLine is null ? file.Base! : file.Head!, newLine ?? oldLine, PipelineWeakenedText.SettingNotTrue(setting), data);
    }
}
