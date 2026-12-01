// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Xping.Core.Diagnostics;

namespace Xping.Core.Config;

/// <summary>Reads <c>.xping.yml</c> (Spec 005 §4, §5, §8, §11).</summary>
public static class ConfigLoader
{
    /// <summary>The largest file read, in UTF-8 bytes (256 KiB).</summary>
    public const int MaxBytes = 262_144;

    /// <summary>At most this many errors are returned, then one "and N more".</summary>
    public const int MaxErrors = 20;

    private const int SupportedMajor = 1;
    private const int KnownMinor = 0;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>Parses and validates config text. Pure: no IO, no clock, no environment.</summary>
    /// <param name="text">The file's text. A leading BOM is ignored.</param>
    /// <param name="path">How diagnostics name the file.</param>
    /// <returns>The config, or null with at least one error diagnostic.</returns>
    public static ConfigLoadResult Parse(string text, string path)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(path);
        if (text.Length > 0 && text[0] == '﻿')
            text = text[1..];

        // Counted in UTF-8 so the limit means the same for a file and for base text from git.
        int bytes = Encoding.UTF8.GetByteCount(text);
        if (bytes > MaxBytes)
        {
            return Fail(path, [], [new(SourcePosition.Start,
                $"the file is {bytes.ToString("N0", CultureInfo.InvariantCulture)} bytes; the limit is 262,144 (256 KiB)")]);
        }

        var errors = new List<ConfigProblem>();
        YamlTree? tree = YamlReader.Read(text, errors);
        if (tree is null)
            return Fail(path, [], errors);

        if (tree.Root is not JsonObject root)
        {
            string actual = tree.Root is null ? "empty" : tree.Root is JsonArray ? "a list" : "a single value";
            errors.Add(new(tree.ValueAt(string.Empty), $"the file must be a mapping of keys, not {actual}"));
            return Fail(path, [], errors);
        }

        var warnings = new List<ConfigProblem>();
        if (root["schemaVersion"] is JsonValue versionNode
            && versionNode.GetValueKind() == JsonValueKind.String
            && TryParseVersion(versionNode.GetValue<string>(), out long major, out long minor))
        {
            if (major != SupportedMajor)
            {
                SourcePosition at = tree.ValueAt("/schemaVersion");
                return new ConfigLoadResult(null, [DiagnosticCodes.Create(
                    DiagnosticCodes.SchemaVersionUnsupported,
                    $"schemaVersion '{versionNode.GetValue<string>()}' is not supported; this Xping reads {SupportedMajor}.x",
                    path, at.Line, at.Column)]);
            }

            if (minor > KnownMinor)
                DropUnknownKeys(root, [], tree, warnings, versionNode.GetValue<string>());
        }

        bool schemaValid = Validate(root, tree, errors);
        errors.AddRange(ConfigChecks.Run(tree));

        // Every schema failure maps to a message, either here or in ConfigChecks; this only guards
        // against binding a tree the schema refused if a future keyword slips through.
        if (!schemaValid && errors.Count == 0)
            errors.Add(new(SourcePosition.Start, "the file doesn't match the config schema"));
        if (errors.Count > 0)
            return Fail(path, warnings, errors);

        return new ConfigLoadResult(ConfigBinder.Bind(root, tree), Sorted(path, warnings, []));
    }

    /// <summary>Reads a config file. A missing file gives the defaults, with no diagnostic.</summary>
    /// <param name="path">The file's path; diagnostics name it as given.</param>
    /// <returns>The config, or null with at least one error diagnostic.</returns>
    public static ConfigLoadResult Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!File.Exists(path))
            return new ConfigLoadResult(XpingConfig.Default, []);

        string text;
        try
        {
            // A file far over the limit is refused without reading it all; the exact count is Parse's.
            if (new FileInfo(path).Length > MaxBytes + 3)
                return Fail(path, [], [new(SourcePosition.Start, "the file is over the limit of 262,144 bytes (256 KiB)")]);
            text = StrictUtf8.GetString(File.ReadAllBytes(path));
        }
        catch (DecoderFallbackException)
        {
            return Fail(path, [], [new(SourcePosition.Start, "the file is not valid UTF-8")]);
        }
        catch (IOException ex)
        {
            return Fail(path, [], [new(SourcePosition.Start, "the file can't be read: " + ex.Message)]);
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail(path, [], [new(SourcePosition.Start, "the file can't be read: " + ex.Message)]);
        }

        return Parse(text, path);
    }

    private static bool Validate(JsonObject root, YamlTree tree, List<ConfigProblem> errors)
    {
        using JsonDocument document = JsonDocument.Parse(root.ToJsonString());
        EvaluationResults results = ConfigSchema.Validator.Evaluate(
            document.RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (!results.IsValid)
            errors.AddRange(ConfigMessages.FromEvaluation(results, tree));
        return results.IsValid;
    }

    // §5: a newer minor may add keys; they are dropped with a warning, and everything known is still
    // validated in full. Only closed mappings drop keys: an unknown category or rule ID is an unknown
    // value of a known key, still an error.
    private static void DropUnknownKeys(
        JsonObject node, List<string> path, YamlTree tree, List<ConfigProblem> warnings, string version)
    {
        JsonObject? schema = ConfigSchema.NodeAt(path);
        IReadOnlyList<string>? known = ConfigSchema.KnownKeys(schema);
        foreach (string key in node.Select(p => p.Key).ToList())
        {
            List<string> child = [.. path, key];
            if (known is not null && !known.Contains(key, StringComparer.Ordinal))
            {
                string where = path.Count == 0 ? "at the root" : "in " + ConfigPaths.Display(path);
                warnings.Add(new(
                    tree.KeyAt(ConfigPaths.Pointer(child)),
                    $"ignored: unknown key '{key}' {where} was written for a newer Xping (schemaVersion {version})"));
                node.Remove(key);
                continue;
            }

            DropUnknownKeysBelow(node[key], child, tree, warnings, version);
        }
    }

    private static void DropUnknownKeysBelow(
        JsonNode? node, List<string> path, YamlTree tree, List<ConfigProblem> warnings, string version)
    {
        switch (node)
        {
            case JsonObject obj:
                DropUnknownKeys(obj, path, tree, warnings, version);
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                    DropUnknownKeysBelow(array[i], [.. path, i.ToString(CultureInfo.InvariantCulture)], tree, warnings, version);
                break;
        }
    }

    private static bool TryParseVersion(string text, out long major, out long minor)
    {
        major = minor = 0;
        int dot = text.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0 || dot == text.Length - 1)
            return false;
        string majorText = text[..dot];
        string minorText = text[(dot + 1)..];
        if (majorText.AsSpan().IndexOfAnyExceptInRange('0', '9') >= 0 || minorText.AsSpan().IndexOfAnyExceptInRange('0', '9') >= 0)
            return false;

        // A number too long for a long is still a version, just not this one: read it as "very large".
        major = long.TryParse(majorText, NumberStyles.None, CultureInfo.InvariantCulture, out long m) ? m : long.MaxValue;
        minor = long.TryParse(minorText, NumberStyles.None, CultureInfo.InvariantCulture, out long n) ? n : long.MaxValue;
        return true;
    }

    private static ConfigLoadResult Fail(string path, List<ConfigProblem> warnings, List<ConfigProblem> errors) =>
        new(null, Sorted(path, warnings, errors));

    // §2, §8: line order, then column; at most MaxErrors errors, then one that counts the rest.
    private static List<Diagnostic> Sorted(string path, List<ConfigProblem> warnings, List<ConfigProblem> errors)
    {
        var all = warnings.Select(w => (Problem: w, Code: DiagnosticCodes.ConfigKeyIgnored))
            .Concat(errors.Select(e => (Problem: e, Code: DiagnosticCodes.ConfigInvalid)))
            .OrderBy(p => p.Problem.Position.Line)
            .ThenBy(p => p.Problem.Position.Column)
            .ToList();
        var diagnostics = new List<Diagnostic>();
        int errorCount = 0;
        int dropped = 0;
        foreach ((ConfigProblem problem, string code) in all)
        {
            if (code == DiagnosticCodes.ConfigInvalid && ++errorCount > MaxErrors)
            {
                dropped++;
                continue;
            }

            diagnostics.Add(DiagnosticCodes.Create(code, problem.Message, path, problem.Position.Line, problem.Position.Column));
        }

        if (dropped > 0)
        {
            string noun = dropped == 1 ? "error" : "errors";
            diagnostics.Add(DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, $"and {dropped} more {noun}", path));
        }

        return diagnostics;
    }
}
