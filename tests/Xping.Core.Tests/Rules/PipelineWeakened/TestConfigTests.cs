// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §6: runsettings, <c>xunit.runner.json</c> and <c>testconfig.json</c>.</summary>
public sealed class TestConfigTests
{
    private const string Settings = "ci/unit.runsettings";
    private const string XunitRunner = "tests/A.Tests/xunit.runner.json";

    [Theory]
    [InlineData("RunConfiguration", "TestCaseFilter")]
    [InlineData("NUnit", "Where")]
    public void AnAddedFilterFires(string section, string name)
    {
        Finding finding = Assert.Single(RunSettings("", Element(section, name, " Category!=Slow ")));

        Assert.Equal("testFilterAdded", finding.Evidence[0].Kind);
        Assert.Equal($"Test filter added: `{name}` `Category!=Slow`.", finding.Message);
        Assert.Equal((name, "Category!=Slow"), (Xp010.Text(finding.Evidence[0], "setting"), Xp010.Text(finding.Evidence[0], "newValue")));
        Assert.Equal(DetectionConfidence.High, finding.Confidence);
    }

    [Fact]
    public void AChangedFilterIsMediumWithCeilingInfo()
    {
        Finding finding = Assert.Single(RunSettings(Element("NUnit", "Where", "a"), Element("NUnit", "Where", "b")));

        Assert.Equal("Test filter `Where` changed from `a` to `b`.", finding.Message);
        Assert.Equal((DetectionConfidence.Medium, PolicyLevel.Info), (finding.Confidence, finding.Ceiling));
        Assert.Equal("a", Xp010.Text(finding.Evidence[0], "oldValue"));
    }

    [Theory]
    [InlineData("a", "")]
    [InlineData("a", "  a\n ")]
    public void ARemovedOrReformattedFilterIsSilent(string old, string @new) =>
        Assert.Empty(RunSettings(Element("NUnit", "Where", old), Element("NUnit", "Where", @new)));

    [Fact]
    public void AnAddedRunsettingsFilterFires() =>
        Assert.Equal(
            ["testFilterAdded"],
            Xp010.Kinds(Xp010.Run(Xp010.Added(Settings, Document(Element("RunConfiguration", "TestCaseFilter", "a"))))));

    [Theory]
    [InlineData("RunConfiguration", "TestSessionTimeout")]
    [InlineData("MSTest", "TestTimeout")]
    [InlineData("NUnit", "DefaultTimeout")]
    public void ATimeoutRaisedFires(string section, string name)
    {
        Finding finding = Assert.Single(RunSettings(Element(section, name, "1000"), Element(section, name, "2000")));

        Assert.Equal("testTimeoutLoosened", finding.Evidence[0].Kind);
        Assert.Equal($"Timeout `{name}` raised from 1000 to 2000.", finding.Message);
        Assert.Equal((1000L, 2000L), (Number(finding, "oldValue"), Number(finding, "newValue")));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    public void ATimeoutSetToZeroFires(string value)
    {
        Finding finding = Assert.Single(RunSettings(Element("MSTest", "TestTimeout", "1000"), Element("MSTest", "TestTimeout", value)));

        Assert.Equal("Timeout `TestTimeout` removed.", finding.Message);
        Assert.Equal(LocationSide.Head, finding.PrimaryLocation!.Side);
    }

    [Fact]
    public void ARemovedTimeoutFiresOnBase()
    {
        Finding finding = Assert.Single(RunSettings(Element("MSTest", "TestTimeout", "1000"), ""));

        Assert.Equal("Timeout `TestTimeout` removed.", finding.Message);
        Assert.Equal((LocationSide.Base, 3), (finding.PrimaryLocation!.Side, finding.PrimaryLocation.Span!.Line));
        Assert.False(finding.Evidence[0].Data.ContainsKey("newValue"));
    }

    [Theory]
    [InlineData("1000", "500")]
    [InlineData("1000", "1000")]
    [InlineData("1000", "soon")]
    [InlineData("soon", "1000")]
    [InlineData("0", "1000")]
    [InlineData("-1", "0")]
    public void ATimeoutLoweredIsSilent(string old, string @new) =>
        Assert.Empty(RunSettings(Element("MSTest", "TestTimeout", old), Element("MSTest", "TestTimeout", @new)));

    [Fact]
    public void ATimeoutAddedWhereNoneWasIsSilent() => Assert.Empty(RunSettings("", Element("MSTest", "TestTimeout", "1000")));

    [Theory]
    [InlineData("RunConfiguration", "TreatNoTestsAsError")]
    [InlineData("MSTest", "MapInconclusiveToFailed")]
    public void ASwitchTurnedOffFires(string section, string name)
    {
        Finding off = Assert.Single(RunSettings(Element(section, name, "True"), Element(section, name, "FALSE")));
        Finding removed = Assert.Single(RunSettings(Element(section, name, "true"), ""));

        Assert.Equal(("failuresIgnored", $"Test failures ignored: `{name}` no longer `true`."), (off.Evidence[0].Kind, off.Message));
        Assert.Equal(LocationSide.Base, removed.PrimaryLocation!.Side);
        Assert.Empty(RunSettings(Element(section, name, "false"), ""));
    }

    [Fact]
    public void MapNotRunnableToFailedDefaultsToTrue()
    {
        string off = Element("MSTest", "MapNotRunnableToFailed", "false");

        Assert.Equal(["failuresIgnored"], Xp010.Kinds(RunSettings("", off)));
        Assert.Empty(RunSettings(Element("MSTest", "MapNotRunnableToFailed", "true"), ""));
        Assert.Empty(RunSettings(off, ""));
    }

    [Fact]
    public void TheLastDuplicateCounts()
    {
        string twice = Element("MSTest", "TestTimeout", "1000") + "\n" + Element("MSTest", "TestTimeout", "5000");

        Assert.Empty(RunSettings(twice, Element("MSTest", "TestTimeout", "4000")));
        Assert.Single(RunSettings(Element("MSTest", "TestTimeout", "4000"), twice));
        Assert.Empty(Xunit("{ \"failSkips\": true, \"failSkips\": false }", "{}"));
        Assert.Empty(Xunit("{ \"failSkips\": true }", "{ \"failSkips\": false, \"failSkips\": true }"));
    }

    [Fact]
    public void ADtdIsRefused()
    {
        string timeout = Element("MSTest", "TestTimeout", "1000");
        string dtd = "<!DOCTYPE x [<!ENTITY e \"9000\">]>\n" + Document(Element("MSTest", "TestTimeout", "&e;"));

        Assert.Empty(Xp010.Run(Xp010.Modified(Settings, Document(timeout), dtd)));
        Assert.Empty(Xp010.Run(Xp010.Modified(Settings, dtd, Document(string.Empty))));
    }

    [Theory]
    [InlineData("<RunSettings><MSTest>", null)]
    [InlineData(null, "<RunSettings>")]
    [InlineData(null, "")]
    public void AnUnreadableSideIsSilent(string? old, string? @new) =>
        Assert.Empty(Xp010.Run(Xp010.Modified(Settings, old ?? Document(Element("MSTest", "TestTimeout", "1")), @new ?? Document(string.Empty))));

    [Theory]
    [InlineData(FileChangeStatus.Modified)]
    [InlineData(FileChangeStatus.Added)]
    public void AnOmittedHeadIsSilent(FileChangeStatus status)
    {
        string? old = status == FileChangeStatus.Added ? null : Document(Element("MSTest", "TestTimeout", "1"));
        SourceFilePair pair = new(Settings, null, status, "other", old, null, ContentOmitted.TooLarge, OmittedSides.New);

        Assert.Empty(Xp010.Run(new ChangedFile(pair, FileRole.TestConfig)));
    }

    [Fact]
    public void ADeletedOrMovedSettingsFileDropsItsTimeout()
    {
        string text = Document(Element("MSTest", "TestTimeout", "1000"));

        Assert.Equal(["testTimeoutLoosened"], Xp010.Kinds(Xp010.Run(Xp010.Deleted(Settings, text))));
        Finding moved = Assert.Single(Xp010.Run(Xp010.Renamed(Settings, "ci/unit.txt", text, text)));
        Assert.Equal((Settings, "ci/unit.txt"), (moved.PrimaryLocation!.Path, moved.PrimaryLocation.HeadPath));
        Assert.Empty(Xp010.Run(Xp010.Renamed(Settings, "qa/unit.runsettings", text, text)));
    }

    [Fact]
    public void AKindChangeIsADeleteAndAnAdd() =>
        Assert.Equal(
            ["testTimeoutLoosened"],
            Xp010.Kinds(Xp010.Run(Xp010.Renamed(Settings, "testconfig.json", Document(Element("MSTest", "TestTimeout", "1000")), "{}"))));

    [Theory]
    [InlineData("{ \"failSkips\": true }", "{ \"failSkips\": false }", true)]
    [InlineData("{ \"failSkips\": true }", "{ \"failSkips\": \"true\" }", true)]
    [InlineData("{ \"failSkips\": true }", "{}", true)]
    [InlineData("{ \"failSkips\": true }", "{ /* c */ \"failSkips\": true, }", false)]
    [InlineData("{ \"failSkips\": false }", "{}", false)]
    [InlineData("{}", "{ \"failSkips\": false }", false)]
    [InlineData("{ \"nested\": { \"failSkips\": true } }", "{}", false)]
    [InlineData("{ \"failSkips\": true }", "{", false)]
    [InlineData("{ \"failSkips\": true, \"x\": \"\\ud800\" }", "{}", false)]
    public void FailSkipsTurnedOffFires(string old, string @new, bool fires) =>
        Assert.Equal(fires ? ["failuresIgnored"] : [], Xp010.Kinds(Xunit(old, @new)));

    [Theory]
    [InlineData("hangDumpTimeout", "{ \"hangDumpTimeout\": 10 }", "{ \"hangDumpTimeout\": 20 }")]
    [InlineData("a.TIMEOUT", "{ \"a\": { \"TIMEOUT\": 10 } }", "{ \"a\": { \"TIMEOUT\": 0 } }")]
    [InlineData("mstest.timeout.test", "{ \"mstest\": { \"timeout\": { \"test\": 10 } } }", "{ \"mstest\": {} }")]
    [InlineData("runs[1].timeout", "{ \"runs\": [1, { \"timeout\": 10 }] }", "{ \"runs\": [1, { \"timeout\": 11 }] }")]
    public void ATestConfigTimeoutFires(string path, string old, string @new)
    {
        Finding finding = Assert.Single(Xp010.Run(Xp010.Modified("testconfig.json", old, @new)));

        Assert.Equal("testTimeoutLoosened", finding.Evidence[0].Kind);
        Assert.Equal(path, Xp010.Text(finding.Evidence[0], "setting"));
    }

    [Theory]
    [InlineData("{ \"timeout\": { \"a\": { \"test\": 10 } } }", "{}")]
    [InlineData("{ \"timeouts\": 10 }", "{}")]
    [InlineData("{ \"timeout\": \"10\" }", "{}")]
    [InlineData("{ \"timeout\": 10 }", "{ \"timeout\": \"20\" }")]
    [InlineData("{ \"timeout\": 10 }", "{ \"timeout\": 1.5 }")]
    [InlineData("{ \"timeout\": 10 }", "{ \"timeout\": 9 }")]
    public void OtherTestConfigValuesAreSilent(string old, string @new) =>
        Assert.Empty(Xp010.Run(Xp010.Modified("testconfig.json", old, @new)));

    [Fact]
    public void AJsonAnchorIsThePropertysLine()
    {
        const string Old = "\r\n{\r\n  // First\r\n  \"a\": { \"b\":\r\n 1 },\r\n  \"timeout\":\r\n    10\r\n}\r\n";
        Finding finding = Assert.Single(Xp010.Run(Xp010.Modified("testconfig.json", Old, "{}")));

        Assert.Equal(6, finding.PrimaryLocation!.Span!.Line);
        Assert.Equal("  \"timeout\":", Xp010.Text(finding.Evidence[0], "text"));
    }

    private static IReadOnlyList<Finding> RunSettings(string old, string @new) => Xp010.Run(Xp010.Modified(Settings, Document(old), Document(@new)));

    private static IReadOnlyList<Finding> Xunit(string old, string @new) => Xp010.Run(Xp010.Modified(XunitRunner, old, @new));

    private static string Document(string content) => $"<RunSettings>\n{content}\n</RunSettings>\n";

    private static string Element(string section, string name, string value) => $"<{section}>\n<{name}>{value}</{name}>\n</{section}>";

    private static long Number(Finding finding, string key) => finding.Evidence[0].Data[key].WholeNumberValue;
}
