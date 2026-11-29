// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Xping.Core.Diagnostics;
using Xping.Testing;

namespace Xping.Core.Tests;

public sealed partial class DiagnosticCodesTests
{
    private static Dictionary<string, string> Declared() =>
        typeof(DiagnosticCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral)
            .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);

    [Fact]
    public void DiagnosticCodesAreUnique()
    {
        List<string> codes = [.. Declared().Values];

        Assert.Equal(codes.Count, codes.Distinct(StringComparer.Ordinal).Count());
        Assert.All(codes, c => Assert.Matches("^XPD[0-9]{3}$", c));
    }

    [Fact]
    public void DiagnosticCodesMatchTheReferencePage()
    {
        string page = File.ReadAllText(RepositoryPaths.Combine("docs", "reference", "diagnostics.md"));

        var documented = RowPattern().Matches(page)
            .Select(m => (Code: m.Groups["code"].Value, Name: m.Groups["name"].Value, Severity: m.Groups["severity"].Value))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();

        var declared = Declared()
            .Select(p => (Code: p.Value, Name: p.Key, Severity: SeverityName(DiagnosticCodes.SeverityOf(p.Value))))
            .OrderBy(r => r.Code, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(declared, documented);
    }

    [Fact]
    public void ADiagnosticCarriesItsCodesSeverity()
    {
        Assert.Equal(DiagnosticSeverity.Error, DiagnosticCodes.Create(DiagnosticCodes.InputUnreadable, "x").Severity);
        Assert.Equal(DiagnosticSeverity.Warning, DiagnosticCodes.Create(DiagnosticCodes.ExecutionSkipped, "x").Severity);
    }

    [Fact]
    public void AnUnknownCodeHasNoSeverity() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => DiagnosticCodes.SeverityOf("XPD999"));

    private static string SeverityName(DiagnosticSeverity severity) => severity switch
    {
        DiagnosticSeverity.Info => "info",
        DiagnosticSeverity.Warning => "warning",
        DiagnosticSeverity.Error => "error",
        _ => throw new ArgumentOutOfRangeException(nameof(severity)),
    };

    [GeneratedRegex(@"^\| (?<code>XPD\d{3}) \| `(?<name>\w+)` \| (?<severity>\w+) \|", RegexOptions.Multiline)]
    private static partial Regex RowPattern();
}
