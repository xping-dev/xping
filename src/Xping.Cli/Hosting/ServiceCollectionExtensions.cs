// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Analysis;
using Xping.Cli.Fingerprints;
using Xping.Cli.Services;
using Xping.Core.Triage;
using Xping.Core.Triage.Providers;
using Xping.Core.Triage.Windowing;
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
        services.AddSingleton<ILocalSessionStoreFactory, LocalSessionStoreFactory>();
        services.AddSingleton<ICiProviderAdapter, GitHubAdapter>();
        services.AddSingleton<ICiProviderAdapter, GitLabAdapter>();
        services.AddSingleton<ICiProviderAdapter, AzureDevOpsAdapter>();
        services.AddSingleton<ProviderContextSource>();
        services.AddSingleton(CheckAnalyzers.Set);

        // The C# writer (Spec 042 §13).
        services.AddSingleton(FingerprintServices.Default);
        services.AddXpingLocalAnalysis();
        return services;
    }

    // TODO(spec): XP005 consumes these. Registered now so the triage engine stays composable.
    private static IServiceCollection AddXpingLocalAnalysis(this IServiceCollection services)
    {
        services.AddSingleton<IWindowResolver, WindowResolver>();
        services.AddSingleton<FindingCoordinator>();
        services.AddSingleton<IFindingProvider, FailureModeProvider>();
        services.AddSingleton<IFindingProvider, RetryProvider>();
        services.AddSingleton<IFindingProvider, DurationProvider>();
        services.AddSingleton<IFindingProvider, VanishedProvider>();
        return services;
    }
}
