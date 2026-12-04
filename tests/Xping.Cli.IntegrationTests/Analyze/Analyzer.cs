// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Xping.Core.Results;
using Xping.Providers.Environment;
using Xping.Reporters.Json;
using Xping.Testing.Cli;

namespace Xping.Cli.IntegrationTests.Analyze;

/// <summary>Runs <c>xping analyze</c> in process and reads what it wrote.</summary>
internal static class Analyzer
{
    public static (int ExitCode, string Output, string Error) Run(
        IReadOnlyList<string> args,
        string? currentDirectory = null,
        IEnvironmentVariableProvider? environment = null,
        Action<IServiceCollection>? configure = null,
        Hosting.CancelKeyHandler? cancelKeys = null)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int exitCode = TestCli.Run(["analyze", .. args], output, error, cancelKeys: cancelKeys, configureServices: services =>
        {
            if (currentDirectory is not null)
                services.AddSingleton<Hosting.IWorkspace>(new StubWorkspace(currentDirectory));
            if (environment is not null)
                services.AddSingleton(environment);
            configure?.Invoke(services);
        });
        return (exitCode, output.ToString(), error.ToString());
    }

    public static CheckResult Read(string json)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(json));
        (CheckResult? result, _) = CheckResultReader.Read(stream);
        return result ?? throw new InvalidOperationException("Not a check result: " + json);
    }

    /// <summary>The result as <see cref="CheckResultJson.ForComparison"/> writes it: no timing, no version.</summary>
    public static string Comparable(string json)
    {
        using var stream = new MemoryStream();
        CheckResultJson.Write(CheckResultJson.ForComparison(Read(json)), stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
