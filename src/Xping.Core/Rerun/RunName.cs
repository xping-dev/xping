// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;

namespace Xping.Core.Rerun;

/// <summary>A run name in its parts (Spec 081 §2, §5.1).</summary>
/// <param name="Name">The run name: what the runner calls the test.</param>
/// <param name="Class">The text before its last dot outside <c>&lt;…&gt;</c>; null without one.</param>
/// <param name="Method">The text after that dot.</param>
/// <param name="HasMethod">
/// Whether <paramref name="Method"/> can be a method of <paramref name="Class"/>. A custom display
/// name (<c>Adds 1.5 items</c>, <c>Loads appsettings.json</c>) can't, and then the runner's own name
/// for the test isn't known.
/// </param>
internal sealed record RunName(string Name, string? Class, string Method, bool HasMethod)
{

    /// <summary>The run name of a test.</summary>
    /// <param name="test">The test.</param>
    /// <returns>Its run name.</returns>
    public static RunName Of(RerunTest test)
    {
        string name = IdentityKeys.RunName(test.FullyQualifiedName, test.ConcreteClass);
        (string? type, string method) = Split(name);

        // Looked for in the declared name too: the run name of an inherited test keeps only the
        // text after the last dot.
        bool hasMethod = DisplayNameText.IsIdentifier(method)
            && !HasWhitespace(type)
            && !HasWhitespace(Split(test.FullyQualifiedName).Type);
        return new RunName(name, type, method, hasMethod);
    }

    private static (string? Type, string Method) Split(string name)
    {
        int dot = LastDotOutsideTypeArguments(name);
        return dot < 0 ? (null, name) : (name[..dot], name[(dot + 1)..]);
    }

    // A fixture's type arguments (<...>) and constructor arguments ((...)) may hold spaces.
    private static bool HasWhitespace(string? type)
    {
        int depth = 0;
        foreach (char c in type ?? "")
        {
            if (c is '<' or '(')
                depth++;
            else if (c is '>' or ')')
                depth = Math.Max(0, depth - 1);
            else if (depth == 0 && char.IsWhiteSpace(c))
                return true;
        }

        return false;
    }

    private static int LastDotOutsideTypeArguments(string text)
    {
        int depth = 0;
        int last = -1;
        for (int i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '<':
                    depth++;
                    break;
                case '>':
                    depth = Math.Max(0, depth - 1);
                    break;
                case '.' when depth == 0:
                    last = i;
                    break;
            }
        }

        return last;
    }
}
