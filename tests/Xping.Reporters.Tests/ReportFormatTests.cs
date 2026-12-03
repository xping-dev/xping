// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Reporters.Tests;

public sealed class ReportFormatTests
{
    [Fact]
    public void TheFormatsAreTextJsonAndSarifOnly() =>
        Assert.Equal([ReportFormat.Text, ReportFormat.Json, ReportFormat.Sarif], Enum.GetValues<ReportFormat>());
}
