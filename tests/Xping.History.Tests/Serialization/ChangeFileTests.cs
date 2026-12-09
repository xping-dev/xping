// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;
using Xping.History.Model;
using Xping.History.Serialization;

namespace Xping.History.Tests.Serialization;

/// <summary>The change file (Spec 083 §5.3) and <c>state.changeTotals</c> (§6).</summary>
public sealed class ChangeFileTests
{
    private const string CommitSha = "3f2b9c1e8d4a4f6b9a0c2e7d5b1f8a93c4d5e6f7";
    private const string ParentSha = "a1b2c3d4e5f60718293a4b5c6d7e8f9012345678";
    private static readonly string Path = HistoryPaths.Change(CommitSha);

    private static ChangeFindingCount F(string ruleId, int count, int suppressed) => new(ruleId, count, suppressed);

    private static ChangeFile Change(params ChangeFindingCount[] findings) =>
        new(HistoryModels.Producer, CommitSha, ParentSha, new DateTimeOffset(2026, 11, 30, 10, 7, 12, TimeSpan.Zero), findings);

    [Fact]
    public void TheChangeFileValidates()
    {
        ChangeFile change = Change(F("XP003", 1, 0), F("XP001", 1, 1));

        ChangeFile read = HistorySchemaTests.Valid(HistoryJson.ReadChange(HistoryJson.Write(change), Path));

        Assert.Equal("changes/3f/" + CommitSha + ".json", Path);
        Assert.Equal((CommitSha, ParentSha, change.RecordedAt), (read.CommitSha, read.ParentSha, read.RecordedAt));
        Assert.Equal([new("XP001", 1, 1), new ChangeFindingCount("XP003", 1, 0)], read.Findings);
    }

    [Fact]
    public void WritingAChangeFileIsCanonical()
    {
        ChangeFile change = Change(F("XP003", 1, 0), F("XP001", 1, 1));

        byte[] written = HistoryJson.Write(change);

        Assert.Equal(
            "{\"schemaVersion\":\"1.0\",\"kind\":\"change\",\"producer\":{\"name\":\"xping\",\"version\":\"0.3.0\"},"
            + "\"commitSha\":\"" + CommitSha + "\",\"parentSha\":\"" + ParentSha + "\",\"recordedAt\":\"2026-11-30T10:07:12.000Z\",\"findings\":[\n"
            + "{\"ruleId\":\"XP001\",\"count\":1,\"suppressed\":1},\n"
            + "{\"ruleId\":\"XP003\",\"count\":1,\"suppressed\":0}\n"
            + "]}\n",
            Encoding.UTF8.GetString(written));
        Assert.Equal(written, HistoryJson.Write(HistoryJson.ReadChange(written, Path).Value!));
    }

    [Fact]
    public void AnEmptyFindingsListIsValid()
    {
        byte[] written = HistoryJson.Write(Change());

        Assert.EndsWith("\"findings\":[]}\n", Encoding.UTF8.GetString(written), StringComparison.Ordinal);
        Assert.Empty(HistorySchemaTests.Valid(HistoryJson.ReadChange(written, Path)).Findings);
    }

    [Theory]
    [InlineData("changes/3f/0000000000000000000000000000000000000000.json")]
    [InlineData("changes/00/3f2b9c1e8d4a4f6b9a0c2e7d5b1f8a93c4d5e6f7.json")]
    [InlineData("changes/3f2b9c1e8d4a4f6b9a0c2e7d5b1f8a93c4d5e6f7.json")]
    [InlineData("runs/3f2b9c1e8d4a4f6b9a0c2e7d5b1f8a93c4d5e6f7.json")]
    public void AChangeFileNotNamedByItsCommitIsInvalid(string path)
    {
        HistoryRead<ChangeFile> read = HistoryJson.ReadChange(HistoryJson.Write(Change()), path);

        Assert.Equal(HistoryReadStatus.Invalid, read.Status);
        Assert.Equal((DiagnosticCodes.HistoryFileInvalid, path), (read.Diagnostic!.Code, read.Diagnostic.File));
        Assert.Contains("the one its commitSha names", read.Diagnostic.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("XP01")]
    [InlineData("XP0001")]
    [InlineData("xp001")]
    [InlineData("XPD013")]
    [InlineData("XP001 ")]
    [InlineData("Acme.Shop")]
    public void ARuleIdOutsideThePatternIsInvalid(string ruleId)
    {
        Assert.Equal(HistoryReadStatus.Invalid, ReadWith(f => f["ruleId"] = ruleId).Status);
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(Change(F(ruleId, 1, 0))));
    }

    [Fact]
    public void AnAllZeroFindingIsInvalid()
    {
        Assert.Equal(HistoryReadStatus.Invalid, ReadWith(f => f["count"] = 0).Status);
        Assert.Equal(HistoryReadStatus.Invalid, ReadWith(f => f["count"] = -1).Status);
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(Change(F("XP001", 0, 0))));

        // Suppressed only is a finding.
        Assert.True(HistoryJson.ReadChange(HistoryJson.Write(Change(F("XP001", 0, 2))), Path).IsValid);
    }

    [Fact]
    public void ARuleIdListedTwiceIsInvalid()
    {
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(Change(F("XP001", 1, 0), F("XP001", 0, 1))));
    }

    [Theory]
    [InlineData("message")]
    [InlineData("level")]
    public void UnknownPropertiesOfANewerMinorAreIgnored(string property)
    {
        JsonObject root = JsonNode.Parse(HistoryJson.Write(Change(F("XP001", 1, 0))))!.AsObject();
        root["schemaVersion"] = "1.4";
        root["findings"]![0]![property] = "x";

        Assert.True(HistoryJson.ReadChange(Encoding.UTF8.GetBytes(root.ToJsonString()), Path).IsValid);
    }

    [Fact]
    public void ChangeTotalsKeepTheirInvariants()
    {
        StatsState state = HistoryModels.State();
        ChangeTotals totals = state.ChangeTotals!;

        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { ChangeTotals = totals with { WithFindings = 4 } }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { ChangeTotals = totals with { Analyzed = 0, WithFindings = 0 } }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { ChangeTotals = totals with { FirstRecordedAt = totals.LastRecordedAt.AddSeconds(1) } }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { ChangeTotals = totals with { Findings = [new("XP001", 1, 0), new("XP001", 1, 0)] } }));
        Assert.Throws<HistoryWriteException>(() => HistoryJson.Write(state with { PrunedRuns = -1 }));

        // Always written, possibly empty, one item per line.
        string text = Encoding.UTF8.GetString(HistoryJson.Write(state with { ChangeTotals = totals with { Findings = [] } }));
        Assert.EndsWith(",\"changeTotals\":{\"analyzed\":3,\"withFindings\":1,\"firstRecordedAt\":\"2026-08-19T10:00:00.000Z\",\"lastRecordedAt\":\"2026-08-28T10:00:00.000Z\",\"findings\":[]}}\n", text, StringComparison.Ordinal);
        Assert.Contains(
            "\"findings\":[\n{\"ruleId\":\"XP001\",\"count\":2,\"suppressed\":0},\n{\"ruleId\":\"XP003\",\"count\":0,\"suppressed\":1}\n]}}\n",
            Encoding.UTF8.GetString(HistoryJson.Write(state)),
            StringComparison.Ordinal);
    }

    private static HistoryRead<ChangeFile> ReadWith(Action<JsonObject> edit)
    {
        JsonObject root = JsonNode.Parse(HistoryJson.Write(Change(F("XP001", 1, 0))))!.AsObject();
        edit(root["findings"]![0]!.AsObject());
        return HistoryJson.ReadChange(Encoding.UTF8.GetBytes(root.ToJsonString()), Path);
    }
}
