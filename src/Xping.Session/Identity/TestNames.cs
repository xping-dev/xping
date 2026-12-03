// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Session.Identity;

/// <summary>
/// The canonical fully qualified name (Spec 002 §4): <c>Namespace.Outer+Inner.Method</c>, written
/// from source (<see cref="Build"/>) or read back from a report (<see cref="FromResult"/>). Every
/// .NET runner already writes this shape, so both sides meet on it.
/// </summary>
public static class TestNames
{
    /// <summary>Writes the name of a method declared in source (§4.2). Open generics take the arity form (<c>Base`1</c>).</summary>
    /// <param name="namespaces">
    /// The enclosing namespace declarations, outermost first (nested blocks, or one file-scoped
    /// namespace); empty for the global namespace.
    /// </param>
    /// <param name="containingTypes">The containing types, outermost first.</param>
    /// <param name="method">The method name.</param>
    /// <returns>The fully qualified name.</returns>
    public static string Build(IEnumerable<string>? namespaces, IReadOnlyList<ContainingType> containingTypes, string method)
    {
        if (string.IsNullOrWhiteSpace(method))
            throw new ArgumentException("A test method has a name.", nameof(method));

        return BuildType(namespaces, containingTypes) + "." + Metadata(method);
    }

    /// <summary>
    /// Writes the name of a type declared in source, as <see cref="Build"/> writes the type part of
    /// a method's name: <c>Namespace.Outer+Inner`1</c>.
    /// </summary>
    /// <param name="namespaces">The enclosing namespace declarations, outermost first; empty for the global namespace.</param>
    /// <param name="containingTypes">The type and the types it is nested in, outermost first.</param>
    /// <returns>The fully qualified type name.</returns>
    public static string BuildType(IEnumerable<string>? namespaces, IReadOnlyList<ContainingType> containingTypes)
    {
        if (containingTypes is null || containingTypes.Count == 0)
            throw new ArgumentException("A test method is declared in a type.", nameof(containingTypes));

        StringBuilder name = new();
        foreach (string segment in (namespaces ?? []).Where(n => !string.IsNullOrWhiteSpace(n)))
            name.Append(Metadata(segment)).Append('.');

        for (int i = 0; i < containingTypes.Count; i++)
        {
            if (i > 0)
                name.Append('+');
            name.Append(Metadata(containingTypes[i].Name));
            if (containingTypes[i].Arity > 0)
                name.Append('`').Append(containingTypes[i].Arity.ToString(CultureInfo.InvariantCulture));
        }

        return name.ToString();
    }

    /// <summary>
    /// Reads the run name from a result (§4.3): the canonical name of the class the test ran on,
    /// plus the method when it can be recovered.
    /// </summary>
    /// <param name="className">The class as the report gives it: TRX <c>TestMethod className</c>, JUnit <c>testcase classname</c>.</param>
    /// <param name="methodName">The method as the report gives it: TRX <c>TestMethod name</c>, JUnit <c>testcase name</c>.</param>
    /// <param name="escaping">The writer's escaping of the method text (§5.1).</param>
    /// <returns>The run name, and whether the method name was recovered.</returns>
    public static ResultName FromResult(string? className, string? methodName, DisplayNameEscaping escaping = DisplayNameEscaping.None)
    {
        string type = (className ?? string.Empty).Trim();
        string method = DisplayNameText.Unescape(methodName ?? string.Empty, escaping).Trim();

        // xUnit writes the full name into the display name.
        if (type.Length > 0 && method.StartsWith(type + ".", StringComparison.Ordinal))
            method = method.Substring(type.Length + 1);

        string head = method;
        if (!DisplayNameText.TryFindArgumentList(method, out int start))
            start = UnreadableListStart(method);
        if (start >= 0)
            head = method.Substring(0, start);

        // JunitXml splits NUnit's "GenericFixture<Int32>.GenericFixtureTest" after the namespace.
        if (SplitShortClass(head) is { } split)
        {
            type = type.Length == 0 ? split.Types : type + "." + split.Types;
            head = split.Method;
        }

        head = head.TrimEnd();
        string? recovered = DisplayNameText.IsIdentifier(head) ? head : WithoutTypeArguments(head);
        if (recovered is not null)
            return new ResultName(Join(type, recovered), MethodRecovered: true);

        // A custom display name: used as it is, so it keys the test but joins nothing in source.
        string text = Collapse(head.Length > 0 ? head : method);
        return new ResultName(Join(type, text), MethodRecovered: false);
    }

    /// <summary>
    /// Rewrites closed generic types to the arity form the source uses (<c>GenericFixture&lt;Int32&gt;</c>
    /// → <c>GenericFixture`1</c>), counting arguments at the top level only. The fingerprint lookup
    /// compares this form; the run name and the key keep the closed one.
    /// </summary>
    /// <param name="runName">A run name.</param>
    /// <returns>The open form.</returns>
    public static string Open(string runName)
    {
        if (runName is null)
            throw new ArgumentNullException(nameof(runName));

        StringBuilder open = new(runName.Length);
        for (int i = 0; i < runName.Length; i++)
        {
            int end = runName[i] == '<' ? DisplayNameText.AngleEnd(runName, i) : -1;
            if (end < 0)
            {
                open.Append(runName[i]);
                continue;
            }

            int arity = 1;
            int depth = 0;
            for (int j = i + 1; j < end; j++)
            {
                if (runName[j] == '<')
                    depth++;
                else if (runName[j] == '>')
                    depth--;
                else if (runName[j] == ',' && depth == 0)
                    arity++;
            }

            open.Append('`').Append(arity.ToString(CultureInfo.InvariantCulture));
            i = end;
        }

        return open.ToString();
    }

    private static string Join(string type, string method) => type.Length == 0 ? method : type + "." + method;

    // A verbatim identifier (@class) is "class" in metadata, which is what runners report.
    private static string Metadata(string name)
    {
        string trimmed = name.Trim();
        return trimmed.Replace("@", string.Empty);
    }

    // An unbalanced list (§5.1 "unparsable") is still an argument list, so the method in front of
    // it is recovered like its siblings' and §7 can demote the method. Cut only when the text
    // before the first '(' reads as a method name, so a custom name such as "Smile :)" stays whole.
    private static int UnreadableListStart(string method)
    {
        int open = method.IndexOf('(');
        if (open <= 0)
            return -1;

        string head = method.Substring(0, open).TrimEnd();
        return DisplayNameText.IsIdentifier(head) || WithoutTypeArguments(head) is not null || SplitShortClass(head) is not null
            ? open
            : -1;
    }

    // "Type{+Type}.Identifier", each Type an identifier with an optional <…>, the '.' outside <…>.
    private static (string Types, string Method)? SplitShortClass(string text)
    {
        int i = 0;
        while (true)
        {
            int length = DisplayNameText.IdentifierLength(text, i);
            if (length == 0)
                return null;
            i += length;
            if (i < text.Length && text[i] == '<')
            {
                int end = DisplayNameText.AngleEnd(text, i);
                if (end < 0)
                    return null;
                i = end + 1;
            }

            if (i < text.Length && text[i] == '+')
            {
                i++;
                continue;
            }

            break;
        }

        if (i >= text.Length || text[i] != '.')
            return null;

        string method = text.Substring(i + 1);
        return DisplayNameText.IsIdentifier(method) ? (text.Substring(0, i), method) : null;
    }

    // "GenericMethod<Int32>" → "GenericMethod"; anything else is not a method name.
    private static string? WithoutTypeArguments(string text)
    {
        int length = DisplayNameText.IdentifierLength(text, 0);
        return length > 0 && length < text.Length && text[length] == '<'
            && DisplayNameText.AngleEnd(text, length) == text.Length - 1
            ? text.Substring(0, length)
            : null;
    }

    private static string Collapse(string text)
    {
        StringBuilder collapsed = new(text.Length);
        bool space = false;
        foreach (char c in text.Trim())
        {
            if (char.IsWhiteSpace(c))
            {
                space = true;
                continue;
            }

            if (space)
                collapsed.Append(' ');
            space = false;
            collapsed.Append(c);
        }

        return collapsed.ToString();
    }
}

/// <summary>A type a test method is declared in, as source names it.</summary>
/// <param name="Name">The type's name, without type parameters.</param>
/// <param name="Arity">The number of type parameters it declares; 0 when it is not generic.</param>
public sealed record ContainingType(string Name, int Arity = 0);

/// <summary>The name read from one result (Spec 002 §4.3).</summary>
/// <param name="RunName">The canonical name of the method on the class the test ran on.</param>
/// <param name="MethodRecovered">
/// Whether the method name was recovered. False for a custom display name, used as the method
/// name as it is: such a test joins nothing in source.
/// </param>
public sealed record ResultName(string RunName, bool MethodRecovered);
