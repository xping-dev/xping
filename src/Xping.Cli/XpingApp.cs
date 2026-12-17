// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.CommandLine.Invocation;
using System.CommandLine.Parsing;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xping.Cli.Analysis;
using Xping.Cli.Check;
using Xping.Cli.Commands;
using Xping.Cli.Fingerprints;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Reporters.Text;

namespace Xping.Cli;

/// <summary>Builds the command tree and runs one invocation.</summary>
internal static class XpingApp
{
    internal const string Description =
        "Xping detects when tests are weakened and backs findings with execution history kept in your own repository.";

    public static RootCommand BuildRootCommand(CliContext context, Option<bool> verbose)
    {
        var root = new RootCommand(Description) { verbose };
        root.Subcommands.Add(CheckCommand.Create(context));
        root.Subcommands.Add(RecordCommand.Create(context));
        root.Subcommands.Add(CaptureCommand.Create(context));
        root.Subcommands.Add(CompactCommand.Create(context));
        root.Subcommands.Add(HistoryCommand.Create(context));
        root.Subcommands.Add(BackfillCommand.Create(context));
        root.Subcommands.Add(StatsCommand.Create(context));
        root.Subcommands.Add(InitCommand.Create(context));
        root.Subcommands.Add(FingerprintCommand.Create(context));
        root.Subcommands.Add(SkillsCommand.Create(context));
        root.Subcommands.Add(AnalyzeCommand.Create(context));

        // The built-in action prints the informational version, build metadata included
        // (2.0.0-alpha.1+<sha>). Scripts compare versions, so print the SemVer alone.
        foreach (Option option in root.Options)
        {
            if (option is VersionOption versionOption)
                versionOption.Action = new PrintVersionAction(context.Output);
        }

        return root;
    }

    /// <summary>The CLI version without build metadata, e.g. <c>2.0.0-alpha.1</c>.</summary>
    internal static string Version { get; } = ReadVersion(withMetadata: false);

    /// <summary>The CLI version with build metadata, e.g. <c>2.0.0-alpha.1+abc1234</c>: a check result's <c>producer.version</c>.</summary>
    internal static string InformationalVersion { get; } = ReadVersion(withMetadata: true);

    private static string ReadVersion(bool withMetadata)
    {
        string? informational = typeof(XpingApp).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        if (string.IsNullOrEmpty(informational))
            return "0.0.0";

        int plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 && !withMetadata ? informational[..plus] : informational;
    }

    private sealed class PrintVersionAction(TextWriter output) : SynchronousCommandLineAction
    {
        public override int Invoke(ParseResult parseResult)
        {
            output.WriteLine(Version);
            return ExitCodes.Success;
        }
    }

    [SuppressMessage("Design", "CA1031", Justification = "The top-level handlers: anything that escapes a command becomes a scrubbed internal error, or Cancelled after Ctrl+C, instead of the runtime's raw message and stack trace.")]
    public static int Run(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error,
        TextReader? input = null,
        Terminals? terminals = null,
        CancelKeyHandler? cancelKeys = null,
        Action<IServiceCollection>? configureServices = null,
        Stream? outputStream = null,
        ReportGlyphs? outputGlyphs = null)
    {
        // outputStream: the raw stdout stream JSON is written to (Spec 034 §3). Null in process (every
        // test): an adapter decodes it into `output`, so stdout is read from one writer.
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(error);
        CancellationToken cancellationToken = cancelKeys?.Token ?? CancellationToken.None;
        GlobalOptions? options = null;

        // Building the services and the parser is inside the try: a crash while starting is still a crash.
        try
        {
            using ServiceProvider services = BuildServices(
                output, error, input ?? TextReader.Null, terminals ?? Terminals.All(false), outputStream, outputGlyphs, configureServices);
            var context = new CliContext(
                output,
                error,
                services.GetRequiredService<IWorkspace>(),
                services.GetRequiredService<IReporterFactory>(),
                services.GetRequiredService<TimeProvider>(),
                services.GetRequiredService<ProviderContextSource>())
            {
                Analyzers = services.GetRequiredService<AnalyzerSet>(),
                Fingerprints = services.GetRequiredService<FingerprintServices>(),
                Results = services.GetRequiredService<ResultServices>(),
                History = services.GetRequiredService<IHistoryStoreFactory>(),
                OutputGlyphs = services.GetRequiredService<ConsoleIO>().OutputGlyphs,
                Log = services.GetRequiredService<ILoggerFactory>().CreateLogger("Xping.Cli.Commands"),
                CancelKeys = cancelKeys,
                Capture = services.GetRequiredService<Capture.CaptureServices>(),
            };
            Option<bool> verbose = CommonOptions.Verbose();

            // No arguments, or the bare word `help`: show help. No arguments is still a usage error.
            bool noArgs = args.Count == 0;
            IReadOnlyList<string> effectiveArgs = noArgs || args[0] == "help" ? ["--help"] : args;
            ParseResult parseResult = BuildRootCommand(context, verbose).Parse(effectiveArgs);

            // System.CommandLine exits 1 on a parse error, which is the "blocked" code here.
            if (parseResult.Action is ParseErrorAction)
            {
                // Scrubbed: the parser quotes what it could not place, and an argument can be a secret.
                foreach (ParseError parseError in parseResult.Errors)
                    error.WriteLine($"xping: {Redaction.Scrub(parseError.Message)}");

                error.WriteLine(CommandPath(parseResult.CommandResult) is { } path
                    ? $"Run `xping {path} --help` for usage."
                    : "Run `xping --help` for usage.");
                return ExitCodes.UsageError;
            }

            options = services.GetRequiredService<GlobalOptions>();
            options.Verbose = parseResult.GetValue(verbose);

            var invocation = new InvocationConfiguration
            {
                Output = output,
                Error = error,
                // Main owns Ctrl+C; the parser's own handler would race it for the same signal.
                ProcessTerminationTimeout = null,
                // Escaping exceptions are reported below, scrubbed. The default handler prints the raw
                // message and stack trace, which is where a token in an exception message would leak.
                EnableDefaultExceptionHandler = false,
            };

            // Blocking is safe: a console app has no synchronization context to deadlock on.
            int exitCode = parseResult.InvokeAsync(invocation, cancellationToken).GetAwaiter().GetResult();
            return noArgs ? ExitCodes.UsageError : exitCode;
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Not only OperationCanceledException: work torn down by Ctrl+C can fail some other way,
            // and the user still asked it to stop.
            error.WriteLine("Cancelled.");
            return ExitCodes.Cancelled;
        }
        catch (Exception ex)
        {
            // Through the printer: an exception message can quote a file name or a value a PR controls.
            DiagnosticPrinter.WriteLine(error, $"xping: internal error: {Redaction.Scrub(ex.Message)}");
            if (options?.Verbose == true)
                DiagnosticPrinter.WriteLines(error, Redaction.Scrub(ex.ToString()));
            return ExitCodes.InternalError;
        }
    }

    private static ServiceProvider BuildServices(
        TextWriter output,
        TextWriter error,
        TextReader input,
        Terminals terminals,
        Stream? outputStream,
        ReportGlyphs? outputGlyphs,
        Action<IServiceCollection>? configureServices)
    {
        var services = new ServiceCollection();

        // No console logger: it writes straight to System.Console, around the output/error seam and
        // into --format json output. The one provider is silent unless --verbose was given.
        services.AddLogging(logging => logging.ClearProviders());
        services.AddSingleton<ILoggerProvider, VerboseLoggerProvider>();
        services.AddXpingCliServices(output, error, input, terminals, outputStream, outputGlyphs);
        configureServices?.Invoke(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }

    private static string? CommandPath(CommandResult result)
    {
        var names = new List<string>();
        for (SymbolResult? current = result; current is CommandResult { Command: not RootCommand } command; current = command.Parent)
            names.Insert(0, command.Command.Name);
        return names.Count == 0 ? null : string.Join(' ', names);
    }
}
