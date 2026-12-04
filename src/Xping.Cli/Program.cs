// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Cli.Hosting;
using Xping.Reporters.Text;

namespace Xping.Cli;

/// <summary>Entry point of the <c>xping</c> executable.</summary>
internal static class Program
{
    internal static int Main(string[] args)
    {
        using var cancellation = new CancellationTokenSource();
        var cancelKeys = new CancelKeyHandler(cancellation);

        void OnCancelKeyPress(object? sender, ConsoleCancelEventArgs e) => e.Cancel = cancelKeys.OnCancelKeyPress();

        // Redirected stdout is read by a program (an agent parsing --format json), so it gets UTF-8
        // whatever the console's code page (Spec 007 §8). A terminal keeps Console.Out, whose encoding
        // is the one the console displays.
        // JSON goes to the raw stream as UTF-8 bytes either way (Spec 034 §3).
        using Stream stdout = Console.OpenStandardOutput();
        TextWriter output = Console.IsOutputRedirected ? StandardOutput(stdout) : Console.Out;

        // The redirected writer is UTF-8, so it shows every glyph; a terminal shows what its encoding can.
        ReportGlyphs glyphs = Console.IsOutputRedirected ? ReportGlyphs.Unicode : ConsoleGlyphs();

        Console.CancelKeyPress += OnCancelKeyPress;
        try
        {
            return XpingApp.Run(
                args, output, Console.Error, Console.In, Terminals.Detect(), cancelKeys, outputStream: stdout, outputGlyphs: glyphs);
        }
        finally
        {
            Console.CancelKeyPress -= OnCancelKeyPress;
        }
    }

    /// <summary>The glyphs the console's output encoding can show; ASCII when it can't be read.</summary>
    /// <returns>The glyphs.</returns>
    internal static ReportGlyphs ConsoleGlyphs()
    {
        try
        {
            return ReportGlyphs.For(Console.OutputEncoding);
        }
        catch (Exception ex) when (ex is IOException or System.Security.SecurityException)
        {
            // No console attached: ASCII is the safe assumption.
            return ReportGlyphs.Ascii;
        }
    }

    /// <summary>A writer over the raw stdout stream: UTF-8 without BOM, flushed on every write as Console.Out is.</summary>
    /// <param name="stream">The standard output stream.</param>
    /// <returns>The writer.</returns>
#pragma warning disable CA2000 // The synchronized wrapper owns the writer and disposes it with itself.
    internal static TextWriter StandardOutput(Stream stream) =>
        TextWriter.Synchronized(new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = true });
#pragma warning restore CA2000
}
