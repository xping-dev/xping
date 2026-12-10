// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Identity;

namespace Xping.Core.Rerun;

/// <summary>A run name in its parts (Spec 081 §2, §5.1).</summary>
/// <param name="Name">The run name: what the runner calls the test.</param>
/// <param name="Class">The text before its last dot outside <c>&lt;…&gt;</c>; null without one.</param>
/// <param name="Method">The text after that dot.</param>
internal sealed record RunName(string Name, string? Class, string Method)
{
    /// <summary>
    /// Whether <see cref="Method"/> can be a method. A custom display name can't, and then the
    /// runner's own name for the test isn't known.
    /// </summary>
    public bool HasMethod => DisplayNameText.IsIdentifier(Method);

    /// <summary>The run name of a test.</summary>
    /// <param name="test">The test.</param>
    /// <returns>Its run name.</returns>
    public static RunName Of(RerunTest test)
    {
        string name = IdentityKeys.RunName(test.FullyQualifiedName, test.ConcreteClass);
        int dot = LastDotOutsideTypeArguments(name);
        return dot < 0 ? new RunName(name, null, name) : new RunName(name, name[..dot], name[(dot + 1)..]);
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
