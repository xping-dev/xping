// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;

namespace Xping.Core.Rules.Inputs;

/// <summary>
/// The sessions of this logical run: imported files and <c>capture</c> attempts (Spec 004 §7.2,
/// owner Spec 023, which replaces it with the assembled run).
/// </summary>
/// <param name="Sessions">The sessions, in no promised order.</param>
public sealed record TestRun(IReadOnlyList<TestSession> Sessions);
