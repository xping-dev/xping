// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xping.Cli;
using Xping.Cli.Hosting;
using Xping.Providers.Environment;
using Xping.Testing.Providers;

namespace Xping.Testing.Cli;

/// <summary>
/// Runs the CLI in process with an empty environment (Spec 008 §13): Xping's own CI is GitHub
/// Actions, and a test that read the process variables would detect GitHub there and nothing on a
/// laptop. A test that needs variables registers its own <see cref="IEnvironmentVariableProvider"/>.
/// Linked into the two CLI test projects.
/// </summary>
internal static class TestCli
{
    public static int Run(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error,
        TextReader? input = null,
        Terminals? terminals = null,
        CancelKeyHandler? cancelKeys = null,
        Action<IServiceCollection>? configureServices = null) =>
        XpingApp.Run(args, output, error, input, terminals, cancelKeys, services =>
        {
            // Registered first, so a test's own registration (the last one) wins.
            services.AddSingleton<IEnvironmentVariableProvider>(new FakeEnvironment());

            // On at every level beside the app's own silent-unless-verbose provider: the verbose
            // lines are built and formatted in every test, and nothing reaches the output.
            services.AddSingleton<ILoggerProvider>(new RecordingLogger());
            configureServices?.Invoke(services);
        });
}
