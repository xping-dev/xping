// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Reporters.Text;

namespace Xping.Cli.Hosting;

/// <summary>
/// The one way a line reaches stderr (Spec 036 §8). Diagnostics quote paths, keys and names that a
/// PR controls, and a CI runner acts on log commands printed there, so every value goes through
/// <see cref="TerminalText.Printable"/>: no control, no line break, no live <c>##vso[</c>, <c>##[</c>
/// or leading <c>::</c>.
/// </summary>
internal static class DiagnosticPrinter
{
    /// <summary>
    /// Writes <c>file:line:column: message</c> (Spec 005 §8), leaving out the parts a diagnostic
    /// doesn't have, with the file and the message made printable.
    /// </summary>
    /// <param name="error">Stderr.</param>
    /// <param name="diagnostic">The diagnostic.</param>
    /// <param name="prefix">Text before the line, such as <c>analyze</c>'s code; the CLI's own words only.</param>
    public static void Write(TextWriter error, Diagnostic diagnostic, string? prefix = null)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(diagnostic);
        error.WriteLine(prefix + Format(diagnostic));
    }

    /// <summary>Writes one line, made printable: a line break in it can't start a second line.</summary>
    /// <param name="error">Stderr.</param>
    /// <param name="line">The line.</param>
    public static void WriteLine(TextWriter error, string line)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(line);
        error.WriteLine(Printable(line));
    }

    /// <summary>
    /// Writes each line of <paramref name="text"/>, each made printable on its own, so a multi-line
    /// text (a stack trace) keeps its lines and none of them starts a command.
    /// </summary>
    /// <param name="error">Stderr.</param>
    /// <param name="text">The text.</param>
    public static void WriteLines(TextWriter error, string text)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(text);
        foreach (string line in text.ReplaceLineEndings("\n").Split('\n'))
            error.WriteLine(Printable(line));
    }

    /// <summary>The line <see cref="Write"/> prints, without a line end.</summary>
    internal static string Format(Diagnostic diagnostic)
    {
        string message = Printable(diagnostic.Message);
        if (diagnostic.File is null)
            return message;
        string location = Printable(diagnostic.File);
        if (diagnostic.Line is { } line)
        {
            location += $":{line}";
            if (diagnostic.Column is { } column)
                location += $":{column}";
        }

        return $"{location}: {message}";
    }

    private static string Printable(string text) => TerminalText.Printable(text, TerminalCharset.Unicode);
}
