// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using System.CommandLine.Completions;
using System.CommandLine.Help;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Cli.Reporting;
using Xping.Providers.Environment;
using Xping.Testing.Providers;

namespace Xping.Cli.Tests.ReferenceDocs;

/// <summary><c>commands.md</c>, from the tree <see cref="XpingApp.BuildRootCommand"/> builds (Spec 046 §6).</summary>
internal static class CommandPage
{
    // Never RootCommand.Name: in tests it is the test host's name.
    private const string RootName = "xping";

    public static GeneratedPage Render() => Render(BuildTree());

    /// <summary>The real tree, built with the CLI's own services; building it reads nothing.</summary>
    public static RootCommand BuildTree()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IEnvironmentVariableProvider>(new FakeEnvironment());
        services.AddXpingCliServices(TextWriter.Null, TextWriter.Null, TextReader.Null, Terminals.All(false));
        using ServiceProvider provider = services.BuildServiceProvider();
        var context = new CliContext(
            TextWriter.Null,
            TextWriter.Null,
            provider.GetRequiredService<IWorkspace>(),
            provider.GetRequiredService<IReporterFactory>(),
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ProviderContextSource>());
        return XpingApp.BuildRootCommand(context, CommonOptions.Verbose());
    }

    public static GeneratedPage Render(RootCommand root)
    {
        ArgumentNullException.ThrowIfNull(root);
        List<string> blocks =
        [
            "# Command reference",
            Markdown.Escape(root.Description ?? throw new InvalidOperationException("The root command has no description.")),
            "Exit codes are listed in [exit-codes.md](exit-codes.md). "
                + "Text output is for people and may change in any release; agents should read `--format json`, which is versioned.",
            Subcommands(root, [RootName]) ?? throw new InvalidOperationException("The root command has no subcommands."),
            "## Global options",
            Markdown.Table(["Option", "Description"], GlobalOptions(root).Select(option => (IReadOnlyList<string>)
            [
                Names(option),
                Markdown.Escape(Markdown.Sentence(option.Description ?? string.Empty))
                    + (option is VersionOption ? " Only on `xping` itself." : string.Empty),
            ])),
        ];

        foreach (Command command in root.Subcommands.Where(c => !c.Hidden))
            AddCommand(command, [RootName], blocks);

        return ReferenceDocs.Page("commands.md", blocks);
    }

    /// <summary>Recursive options, then help and version: listed once, never per command (§6).</summary>
    public static IEnumerable<Option> GlobalOptions(RootCommand root) =>
        root.Options.Where(o => !o.Hidden && IsGlobal(o));

    public static bool IsGlobal(Option option) => option.Recursive || option is HelpOption or VersionOption;

    public static string Heading(IReadOnlyList<string> path) => string.Join(" ", path);

    private static void AddCommand(Command command, IReadOnlyList<string> parent, List<string> blocks)
    {
        string[] path = [.. parent, command.Name];
        Option[] options = [.. command.Options.Where(o => !o.Hidden && !IsGlobal(o))];
        Argument[] arguments = [.. command.Arguments.Where(a => !a.Hidden)];

        blocks.Add("## " + Heading(path));
        blocks.Add(Markdown.Escape(command.Description ?? throw new InvalidOperationException($"{Heading(path)} has no description.")));
        blocks.Add("```text\n" + Usage(path, command, arguments, options) + "\n```");
        if (Subcommands(command, path) is { } list)
            blocks.Add(list);

        if (arguments.Length > 0)
        {
            blocks.Add(Markdown.Table(["Argument", "Arity", "Description"], arguments.Select(argument => (IReadOnlyList<string>)
            [
                Markdown.CodeCell("<" + argument.Name + ">"),
                Arity(argument.Arity),
                Markdown.Escape(argument.Description ?? string.Empty),
            ])));
        }

        if (options.Length > 0)
        {
            blocks.Add(Markdown.Table(["Option", "Value", "Default", "Description"], options.Select(option => (IReadOnlyList<string>)
            [
                Names(option),
                Value(option),
                Default(option),
                Markdown.Escape(option.Description ?? string.Empty),
            ])));
        }

        foreach (Command sub in command.Subcommands.Where(c => !c.Hidden))
            AddCommand(sub, path, blocks);
    }

    private static string? Subcommands(Command command, IReadOnlyList<string> path)
    {
        Command[] subs = [.. command.Subcommands.Where(c => !c.Hidden)];
        if (subs.Length == 0)
            return null;

        return Markdown.Table(["Command", "Description"], subs.Select(sub =>
        {
            string heading = Heading([.. path, sub.Name]);
            return (IReadOnlyList<string>)
                [$"[{heading}](#{Markdown.Anchor(heading)})", Markdown.Escape(sub.Description ?? string.Empty)];
        }));
    }

    private static string Usage(IReadOnlyList<string> path, Command command, Argument[] arguments, Option[] options)
    {
        List<string> parts = [.. path];
        if (command.Subcommands.Any(c => !c.Hidden))
            parts.Add("<command>");
        foreach (Argument argument in arguments)
        {
            string name = "<" + argument.Name + ">" + (argument.Arity.MaximumNumberOfValues > 1 ? "..." : string.Empty);
            parts.Add(argument.Arity.MinimumNumberOfValues == 0 ? "[" + name + "]" : name);
        }

        if (options.Length > 0)
            parts.Add("[options]");
        return string.Join(" ", parts);
    }

    /// <summary>The name, then every alias in the tree's order except System.CommandLine's <c>/h</c> forms.</summary>
    private static string Names(Option option) =>
        string.Join(", ", new[] { option.Name }
            .Concat(option.Aliases.Where(alias => !alias.StartsWith('/')))
            .Select(Markdown.CodeCell));

    private static string Value(Option option)
    {
        if (IsFlag(option))
            return string.Empty;

        string[] allowed = AllowedValues(option);
        if (allowed.Length > 0)
            return string.Join(", ", allowed.Select(Markdown.CodeCell));
        return Markdown.CodeCell("<" + (option.HelpName ?? "value") + ">");
    }

    private static string Default(Option option)
    {
        if (option.Required)
            return "required";
        if (IsFlag(option) || !option.HasDefaultValue)
            return string.Empty;

        object? value = option.GetDefaultValue();
        if (value is null)
            return string.Empty;

        string text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

        // An enum default prints as its member name (Text); show the spelling the option accepts (text).
        string? accepted = AllowedValues(option).FirstOrDefault(v => string.Equals(v, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(v.Replace("-", string.Empty, StringComparison.Ordinal), text, StringComparison.OrdinalIgnoreCase));
        return Markdown.CodeCell(accepted ?? text);
    }

    private static string[] AllowedValues(Option option) =>
        [.. option.GetCompletions(CompletionContext.Empty).Select(item => item.Label)];

    private static bool IsFlag(Option option) => option.ValueType == typeof(bool) && option.Arity.MaximumNumberOfValues <= 1
        && option.Arity.MinimumNumberOfValues == 0;

    private static string Arity(ArgumentArity arity) => (arity.MinimumNumberOfValues, arity.MaximumNumberOfValues) switch
    {
        (0, 1) => "zero or one",
        (1, 1) => "one",
        (0, > 1) => "zero or more",
        (1, > 1) => "one or more",
        (int min, int max) when min == max => $"exactly {min.ToString(CultureInfo.InvariantCulture)}",
        (int min, int max) => $"{min.ToString(CultureInfo.InvariantCulture)} to {max.ToString(CultureInfo.InvariantCulture)}",
    };
}
