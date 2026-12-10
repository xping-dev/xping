// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Core.Rerun;

/// <summary>What a placeholder stands for (Spec 081 §7.2).</summary>
internal enum TemplateValue
{
    Name,
    Fqn,
    Class,
    Method,
    File,
    Results,
}

/// <summary>A piece of a template token: literal text, or a placeholder.</summary>
/// <param name="Text">The text; empty for a placeholder.</param>
/// <param name="Value">The placeholder; null for text.</param>
/// <param name="Regex">Whether the value is escaped for a regular expression.</param>
internal sealed record TemplatePart(string Text, TemplateValue? Value, bool Regex);

/// <summary>A template split into its argv.</summary>
/// <param name="Tokens">The argv, each element in its parts.</param>
/// <param name="Errors">What is wrong with it; the tokens are meaningless when there is any.</param>
internal sealed record ParsedTemplate(
    IReadOnlyList<IReadOnlyList<TemplatePart>> Tokens, IReadOnlyList<string> Errors)
{
    /// <summary>The placeholders it uses.</summary>
    public IReadOnlySet<TemplateValue> Values { get; } =
        Tokens.SelectMany(t => t).Where(p => p.Value is not null).Select(p => p.Value!.Value).ToHashSet();
}

/// <summary>Splits a template into argv without a shell (Spec 081 §7.1).</summary>
internal sealed class TemplateParser
{
    // Stands for a quoted character or a placeholder where only unquoted text counts: nothing a
    // shell gives a meaning.
    private const char Opaque = '\uFFFF';

    private readonly string _text;
    private readonly List<IReadOnlyList<TemplatePart>> _tokens = [];
    private readonly List<string> _errors = [];
    private readonly StringBuilder _literal = new();
    private readonly StringBuilder _unquoted = new();
    private List<TemplatePart>? _token;
    private int _position;

    private TemplateParser(string text) => _text = text;

    /// <summary>Parses a template.</summary>
    /// <param name="text">The template.</param>
    /// <returns>Its tokens and errors.</returns>
    public static ParsedTemplate Parse(string text) => new TemplateParser(text).Parse();

    private ParsedTemplate Parse()
    {
        char quote = '\0';
        for (; _position < _text.Length; _position++)
        {
            char c = _text[_position];
            char next = _position + 1 < _text.Length ? _text[_position + 1] : '\0';

            if (quote == '\0' && char.IsWhiteSpace(c))
            {
                EndToken();
                continue;
            }

            _token ??= [];
            if (c == quote || (quote == '\0' && c is '"' or '\''))
            {
                quote = quote == '\0' ? c : '\0';
                _unquoted.Append(Opaque);
                continue;
            }

            if (c == '$' && quote != '\'' && (next is '{' or '_' || char.IsAsciiLetter(next)))
                Error("'$' is not expanded: there is no shell; write a literal $ inside '…'");

            if (c is '{' or '}' && next == c)
            {
                Append(c, quote);
                _position++;
            }
            else if (c == '{')
            {
                Placeholder();
            }
            else if (quote == '"' && c == '\\' && next is '"' or '\\')
            {
                Append(next, quote);
                _position++;
            }
            else
            {
                Append(c, quote);
            }
        }

        EndToken();
        if (quote != '\0')
            Error($"unbalanced quote {quote}");
        Finish();
        return new ParsedTemplate(_tokens, [.. _errors.Distinct(StringComparer.Ordinal)]);
    }

    private void Finish()
    {
        if (_tokens.Count == 0 || _tokens[0] is [{ Value: null, Text: "" }])
            Error("no program to run");

        // Any other error may be the reason there is none.
        else if (_errors.Count == 0 && !_tokens.SelectMany(t => t).Any(p => p.Value is not null and not TemplateValue.Results))
            Error("no test placeholder: it would re-run every test; use name, fqn, class, method or file");
    }

    private void Placeholder()
    {
        int end = _text.IndexOf('}', _position);
        if (end < 0)
        {
            Error("'{' without '}'; write a literal brace as '{{'");
            _position = _text.Length;
            return;
        }

        string content = _text[(_position + 1)..end];
        _position = end;
        int colon = content.IndexOf(':', StringComparison.Ordinal);
        string name = colon < 0 ? content : content[..colon];
        TemplateValue? value = name switch
        {
            "name" => TemplateValue.Name,
            "fqn" => TemplateValue.Fqn,
            "class" => TemplateValue.Class,
            "method" => TemplateValue.Method,
            "file" => TemplateValue.File,
            "results" => TemplateValue.Results,
            _ => null,
        };

        if (content.Length == 0)
            Error("empty placeholder '{}'");
        else if (value is null)
            Error($"unknown placeholder '{{{content}}}'; use name, fqn, class, method, file or results");
        else if (colon >= 0 && content[(colon + 1)..] != "regex")
            Error($"unknown modifier in '{{{content}}}'; use {{{name}:regex}}");

        FlushLiteral();
        _token!.Add(new TemplatePart("", value ?? TemplateValue.Name, colon >= 0));
        _unquoted.Append(Opaque);
    }

    private void Append(char c, char quote)
    {
        _literal.Append(c);
        _unquoted.Append(quote == '\0' ? c : Opaque);
    }

    private void FlushLiteral()
    {
        if (_literal.Length > 0)
            _token!.Add(new TemplatePart(_literal.ToString(), null, false));
        _literal.Clear();
    }

    private void EndToken()
    {
        if (_token is null)
            return;

        FlushLiteral();
        if (_token.Count == 0)
            _token.Add(new TemplatePart("", null, false));
        _tokens.Add(_token);
        _token = null;

        if (ShellSyntax(_unquoted.ToString()) is { } syntax)
            Error($"shell syntax '{syntax}' does nothing: there is no shell; quote it to pass it on");
        _unquoted.Clear();
    }

    private static string? ShellSyntax(string token) =>
        token is "&" or "&&" or "|" or "||" or "|&" or ";" ? token
        : Array.Find([">", "<", "1>", "2>"], s => token.StartsWith(s, StringComparison.Ordinal))
            ?? Array.Find(["&&", "||", "`", "$("], s => token.Contains(s, StringComparison.Ordinal));

    private void Error(string message) => _errors.Add(message);
}
