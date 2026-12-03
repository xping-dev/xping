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
    /// Loads <c>samples/providers/&lt;provider&gt;/&lt;name&gt;.env</c>: <c>KEY=value</c> lines, blank
    /// lines and <c>#</c> comments skipped. When <c>&lt;name&gt;.event.json</c> sits beside it,
    /// <c>GITHUB_EVENT_PATH</c> points at it.
    /// </summary>
    public static FakeEnvironment Fixture(string provider, string name)
    {
        string directory = RepositoryPaths.Combine("samples", "providers", provider);
        Dictionary<string, string> variables = new(StringComparer.Ordinal);
        foreach (string line in File.ReadLines(Path.Combine(directory, name + ".env")))
        {
            if (line.Length == 0 || line.StartsWith('#'))
                continue;

            int equals = line.IndexOf('=', StringComparison.Ordinal);
            if (equals <= 0)
                throw new InvalidDataException($"{provider}/{name}.env: '{line}' is not KEY=value.");
            variables[line[..equals]] = line[(equals + 1)..];
        }

        string eventFile = Path.Combine(directory, name + ".event.json");
        if (File.Exists(eventFile))
            variables["GITHUB_EVENT_PATH"] = eventFile;

        return new FakeEnvironment(variables);
    }

    /// <summary>The fixture names of a provider, for theories over every fixture.</summary>
    public static IEnumerable<string> FixtureNames(string provider) =>
        Directory.GetFiles(RepositoryPaths.Combine("samples", "providers", provider), "*.env")
            .Select(Path.GetFileNameWithoutExtension)
            .OfType<string>()
            .Order(StringComparer.Ordinal);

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
