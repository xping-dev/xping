// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Analysis;
using Xping.Cli.Check;
using Xping.Cli.Fingerprints;
using Xping.Cli.History;
using Xping.Core.Git;
using Xping.Providers;
using Xping.Providers.AzureDevOps;
using Xping.Providers.Environment;
using Xping.Providers.GitHub;
using Xping.Providers.GitLab;
using Xping.Reporters.Text;

namespace Xping.Cli.Hosting;

/// <summary>The CLI's service registrations.</summary>
internal static class ServiceCollectionExtensions
{
    public static IServiceCollection AddXpingCliServices(
        this IServiceCollection services,
        TextWriter output,
        TextWriter error,
        TextReader input,
        Terminals terminals,
        Stream? outputStream = null,
        ReportGlyphs? outputGlyphs = null)
    {
        services.AddSingleton(new ConsoleIO(output, error, input, terminals, outputStream, outputGlyphs));
        services.AddSingleton<GlobalOptions>();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IEnvironmentVariableProvider, ProcessEnvironment>();
        services.AddSingleton<IWorkspace, GitWorkspace>();
        services.AddSingleton<IReporterFactory, CliReporters>();
        services.AddSingleton<ICiProviderAdapter, GitHubAdapter>();
        services.AddSingleton<ICiProviderAdapter, GitLabAdapter>();
        services.AddSingleton<ICiProviderAdapter, AzureDevOpsAdapter>();
        services.AddSingleton<ProviderContextSource>();

        // Runs the history store's git calls; a test records them (Spec 083 §12.2).
        services.AddSingleton(new GitRunner());

        // The one place that opens a history store (Spec 026 §7).
        services.AddSingleton(sp => new HistoryStores(sp.GetRequiredService<GitRunner>(), sp.GetRequiredService<TimeProvider>()));
        services.AddSingleton<IHistoryStoreFactory>(sp => sp.GetRequiredService<HistoryStores>());
        services.AddSingleton(CheckAnalyzers.Set);
        services.AddSingleton(ResultServices.Default);
        services.AddSingleton(Capture.CaptureServices.Default);

        // The C# writer (Spec 042 §13).
        services.AddSingleton(FingerprintServices.Default);
        return services;
    }
}
