// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Testing;

namespace Xping.Core.Tests.Config;

internal static class ConfigTestHelpers
{
    public const string FileLabel = ".xping.yml";

    public static string SamplesDirectory { get; } = RepositoryPaths.Combine("samples", "config");

    public static ConfigLoadResult Parse(string text) => ConfigLoader.Parse(text, FileLabel);

    public static XpingConfig Valid(string text)
    {
        ConfigLoadResult result = Parse(text);
        Assert.True(result.Config is not null, Describe(result));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
        return result.Config!;
    }

    public static List<Diagnostic> Errors(string text)
    {
        ConfigLoadResult result = Parse(text);
        Assert.Null(result.Config);
        List<Diagnostic> errors = [.. result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)];
        Assert.NotEmpty(errors);
        return errors;
    }

    public static Diagnostic SingleError(string text)
    {
        List<Diagnostic> errors = Errors(text);
        Assert.True(errors.Count == 1, string.Join(Environment.NewLine, errors.Select(Format)));
        return errors[0];
    }

    public static string Describe(ConfigLoadResult result) =>
        string.Join(Environment.NewLine, result.Diagnostics.Select(Format));

    public static string Format(Diagnostic d) => $"{d.Code} {d.File}:{d.Line}:{d.Column}: {d.Message}";
}
