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

    public string? GetVariable(string name) => _variables.TryGetValue(name, out string? value) ? value : null;
}
