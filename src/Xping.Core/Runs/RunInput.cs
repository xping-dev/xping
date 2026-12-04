// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Rules.Inputs;
using Xping.Session.Models;

namespace Xping.Core.Runs;

/// <summary>One session given to <see cref="RunAssembler"/>.</summary>
/// <param name="Session">The session, as imported.</param>
/// <param name="File">The file it was read from, for diagnostics only; null when it has none.</param>
public sealed record RunInput(TestSession Session, string? File);

/// <summary>What <see cref="RunAssembler.Assemble"/> returns.</summary>
/// <param name="Run">The assembled run.</param>
/// <param name="Diagnostics">XPD038, XPD039 and XPD040, by environment.</param>
public sealed record RunAssembly(TestRun Run, IReadOnlyList<Diagnostic> Diagnostics);
