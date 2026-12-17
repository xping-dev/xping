// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Environment;

namespace Xping.Testing.Providers;

/// <summary>
/// An environment holding only the variables a test sets: tests never see the host's own CI
/// variables (AGENTS.md). Linked into the test projects that reference the provider abstractions.
/// </summary>
internal sealed class FakeEnvironment : IEnvironmentVariableProvider
{
    private readonly Dictionary<string, string> _variables;

    public FakeEnvironment(params (string Name, string Value)[] variables) =>
        _variables = variables.ToDictionary(v => v.Name, v => v.Value, StringComparer.Ordinal);

    private FakeEnvironment(Dictionary<string, string> variables) => _variables = variables;

    public IReadOnlyDictionary<string, string> Variables => _variables;

    /// <summary>
    /// Loads a fixture of <c>samples/providers/&lt;provider&gt;/</c>: the recorded <c>&lt;name&gt;/env</c>
    /// (Spec 047 §3.1), else the hand-written <c>&lt;name&gt;.env</c>. <c>KEY=value</c> lines, blank lines
    /// and <c>#</c> comments skipped. <c>GITHUB_EVENT_PATH</c> points at the fixture's event file, when it
    /// has one.
    /// </summary>
    public static FakeEnvironment Fixture(string provider, string name)
    {
        string file = File(provider, name, "env");
        Dictionary<string, string> variables = new(StringComparer.Ordinal);
        foreach (string line in System.IO.File.ReadLines(file))
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
                throw new InvalidDataException($"{file}: '{line}' is not KEY=value.");
            variables[line[..equals]] = line[(equals + 1)..];
        }

        string eventFile = File(provider, name, "event.json");
        if (System.IO.File.Exists(eventFile))
            variables["GITHUB_EVENT_PATH"] = eventFile;

        return new FakeEnvironment(variables);
    }

    /// <summary>The fixture names of a provider, recorded and hand-written, for theories over every fixture.</summary>
    public static IEnumerable<string> FixtureNames(string provider) =>
        Directory.GetFiles(RepositoryPaths.Combine("samples", "providers", provider), "*.env")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Concat(RecordedNames(provider))
            .Order(StringComparer.Ordinal);

    /// <summary>The recorded fixture names of a provider: the folders that hold an <c>env</c> file.</summary>
    public static IEnumerable<string> RecordedNames(string provider) =>
        Directory.GetDirectories(RepositoryPaths.Combine("samples", "providers", provider))
            .Where(directory => System.IO.File.Exists(Path.Combine(directory, "env")))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal);

    /// <summary>The path of one of a fixture's files: <c>env</c>, <c>event.json</c>, <c>environment.json</c>.</summary>
    public static string File(string provider, string name, string file)
    {
        string recorded = RepositoryPaths.Combine("samples", "providers", provider, name);
        return Directory.Exists(recorded) ? Path.Combine(recorded, file) : recorded + "." + file;
    }

    /// <summary>A copy with <paramref name="changes"/> applied; a <see langword="null"/> value removes the variable.</summary>
    public FakeEnvironment With(params (string Name, string? Value)[] changes)
    {
        Dictionary<string, string> variables = new(_variables, StringComparer.Ordinal);
        foreach ((string name, string? value) in changes)
        {
            if (value is null)
                variables.Remove(name);
            else
                variables[name] = value;
        }

        return new FakeEnvironment(variables);
    }

    public string? GetVariable(string name) => _variables.TryGetValue(name, out string? value) ? value : null;
}
