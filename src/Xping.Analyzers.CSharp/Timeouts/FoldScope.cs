// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Timeouts;

/// <summary>
/// Where the names of a value are looked up (Spec 014 §5.2): the locals of the method it is written
/// in and, in a followed helper (§10), each parameter's argument at the call site, folded in the
/// caller's scope. Folding the caller's own syntax, not a substituted copy, keeps every name attached
/// to the tree, so a field is still found in the class that declares it.
/// </summary>
internal sealed class FoldScope
{
    private readonly FollowedHelper? _helper;
    private readonly FoldScope? _caller;

    /// <summary>The scope of the test's own syntax.</summary>
    /// <param name="locals">The test's locals.</param>
    public FoldScope(LocalScope locals)
    {
        ArgumentNullException.ThrowIfNull(locals);
        Locals = locals;
    }

    /// <summary>The scope of a followed helper's syntax.</summary>
    /// <param name="helper">The helper and its call site's arguments.</param>
    /// <param name="caller">The caller's scope.</param>
    public FoldScope(FollowedHelper helper, FoldScope caller)
    {
        ArgumentNullException.ThrowIfNull(helper);
        ArgumentNullException.ThrowIfNull(caller);
        Locals = helper.Scope;
        _helper = helper;
        _caller = caller;
    }

    /// <summary>The locals of the method the syntax is written in.</summary>
    public LocalScope Locals { get; }

    /// <summary>
    /// Whether the name is a parameter of the followed helper. When it is, <paramref name="argument"/>
    /// is the call's argument (null when the parameter can't be mapped, Spec 013 §12.2, or the
    /// helper writes it again, §5.2) and
    /// <paramref name="scope"/> where its names are looked up: the caller's, or none for the
    /// parameter's own default value, which is the helper class's constant.
    /// </summary>
    /// <param name="name">The name.</param>
    /// <param name="argument">The argument, or null.</param>
    /// <param name="scope">The argument's scope.</param>
    /// <returns>True when the name is a helper parameter.</returns>
    public bool IsParameter(string name, out ExpressionSyntax? argument, out FoldScope? scope)
    {
        argument = null;
        scope = null;
        if (_helper is null || !_helper.Arguments.TryGetValue(name, out argument))
            return false;

        // §5.2: a parameter the helper writes again no longer holds the call's argument.
        if (_helper.Scope.IsWritten(name))
        {
            argument = null;
            return true;
        }

        if (argument is not null && !_helper.Method.Span.Contains(argument.Span))
            scope = _caller;
        return true;
    }
}
