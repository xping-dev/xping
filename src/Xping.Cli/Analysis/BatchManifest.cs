// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xping.Core.Diagnostics;
using Xping.Providers;

namespace Xping.Cli.Analysis;

/// <summary>One tuple of an <c>analyze</c> manifest (Spec 027 §4).</summary>
/// <param name="Line">The manifest line it was read from, 1-based.</param>
/// <param name="Id">Names the output files; safe as a file name (§4).</param>
/// <param name="Repo">The repository, absolute: relative paths resolved against the manifest's directory.</param>
/// <param name="Base">The base revision as written.</param>
/// <param name="Head">The head revision as written.</param>
/// <param name="Agent">Whether the change is marked as agent-authored.</param>
/// <param name="Title">The pull request's title, cut as Spec 008 §3.1 cuts it; null when absent.</param>
/// <param name="Description">The pull request's description, cut as Spec 008 §3.1 cuts it; null when absent.</param>
/// <param name="RepoAsWritten">The manifest's <c>repo</c> value, for XPD017 and XPD047 (§5.1).</param>
internal sealed record BatchTuple(
    int Line,
    string Id,
    string Repo,
    string Base,
    string Head,
    bool Agent,
    string? Title,
    string? Description,
    string RepoAsWritten);

/// <summary>
/// Reads and checks an <c>analyze</c> manifest (Spec 027 §4): UTF-8 JSON Lines, one tuple per line.
/// The whole file is checked before any tuple runs, so a typo on line 9 000 doesn't stop a run
/// halfway.
/// </summary>
internal static partial class BatchManifest
{
    /// <summary>The largest manifest read, in bytes.</summary>
    public const long MaxBytes = 64L * 1024 * 1024;

    /// <summary>The most tuples one manifest holds.</summary>
    public const int MaxTuples = 100_000;

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly string[] Known = ["id", "repo", "base", "head", "agent", "title", "description"];

    /// <summary>Reads the manifest; every problem is an XPD045 and then no tuple is returned.</summary>
    /// <param name="path">The manifest's absolute path.</param>
    /// <param name="shownAs">How diagnostics name the file: the path as the user gave it. Default: <paramref name="path"/>.</param>
    /// <returns>The tuples in manifest order, or none and the problems.</returns>
    public static (IReadOnlyList<BatchTuple> Tuples, IReadOnlyList<Diagnostic> Diagnostics) Read(string path, string? shownAs = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        string file = shownAs ?? path;

        byte[] bytes;
        try
        {
            FileInfo info = new(path);
            if (!info.Exists)
                return Fail(Problem(file, null, "The manifest doesn't exist."));
            if (info.Length > MaxBytes)
                return Fail(Problem(file, null, $"The manifest is over {MaxBytes / (1024 * 1024)} MiB. Split it (split -l) and run one process per part."));
            bytes = File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            return Fail(Problem(file, null, $"The manifest can't be read: {ex.Message}"));
        }

        // Checked again: the file may have grown between the two reads.
        if (bytes.LongLength > MaxBytes)
            return Fail(Problem(file, null, $"The manifest is over {MaxBytes / (1024 * 1024)} MiB."));

        string text;
        try
        {
            ReadOnlySpan<byte> content = bytes;
            if (content.StartsWith(Encoding.UTF8.Preamble))
                content = content[Encoding.UTF8.Preamble.Length..];
            text = StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return Fail(Problem(file, null, "The manifest is not UTF-8."));
        }

        string directory = Path.GetDirectoryName(path) ?? path;
        List<BatchTuple> tuples = [];
        List<Diagnostic> problems = [];
        Dictionary<string, int> ids = new(StringComparer.OrdinalIgnoreCase);
        string[] lines = text.Split('\n');
        int count = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i].TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line))
                continue;

            count++;
            int number = i + 1;
            BatchTuple? tuple = ReadLine(line, number, file, directory, problems, out string? id);

            // Checked even on a line with other problems: a repeat is a problem of its own (§4).
            if (id is not null)
            {
                if (ids.TryGetValue(id, out int first))
                {
                    problems.Add(Problem(file, number, $"The id '{id}' is already used on line {first} (ids are compared ignoring case)."));
                    continue;
                }

                ids.Add(id, number);
            }

            if (tuple is not null)
                tuples.Add(tuple);
        }

        if (count > MaxTuples)
            problems.Add(Problem(file, null, $"The manifest has {count} tuples; at most {MaxTuples} are read. Split it (split -l)."));

        return problems.Count > 0 ? ([], problems) : (tuples, []);
    }

    private static BatchTuple? ReadLine(string line, int number, string file, string directory, List<Diagnostic> problems, out string? id)
    {
        int before = problems.Count;
        id = null;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(line);
        }
        catch (JsonException ex)
        {
            problems.Add(Problem(file, number, $"The line is not valid JSON: {ex.Message}"));
            return null;
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                problems.Add(Problem(file, number, "The line is not a JSON object."));
                return null;
            }

            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (JsonProperty property in root.EnumerateObject())
            {
                if (!Known.Contains(property.Name, StringComparer.Ordinal))
                    problems.Add(Problem(file, number, $"Unknown property '{property.Name}'. Known: {string.Join(", ", Known)}."));
                else if (!seen.Add(property.Name))
                    problems.Add(Problem(file, number, $"The property '{property.Name}' is given twice."));
            }

            id = RequiredString(root, "id", number, file, problems);
            string? repo = RequiredString(root, "repo", number, file, problems);
            string? baseRev = RequiredString(root, "base", number, file, problems);
            string? head = RequiredString(root, "head", number, file, problems);
            bool? agent = OptionalBoolean(root, "agent", number, file, problems);
            string? title = OptionalString(root, "title", number, file, problems);
            string? description = OptionalString(root, "description", number, file, problems);

            if (id is not null && !IsSafeId(id))
            {
                problems.Add(Problem(
                    file,
                    number,
                    $"The id '{id}' is not allowed: 1 to 100 of A-Z, a-z, 0-9, '.', '_', '-', starting with a letter or digit, and not a Windows device name."));
            }

            string? resolved = null;
            if (repo is not null)
            {
                try
                {
                    resolved = Path.GetFullPath(repo, directory);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    problems.Add(Problem(file, number, $"The repo '{repo}' is not a valid path: {ex.Message}"));
                }
            }

            if (problems.Count > before)
                return null;

            return new BatchTuple(
                number,
                id!,
                resolved!,
                baseRev!,
                head!,
                agent ?? false,
                ProviderText.Cut(title, PullRequestRef.MaxTitleLength),
                ProviderText.Cut(description, PullRequestRef.MaxDescriptionLength),
                repo!);
        }
    }

    /// <summary>§4: a safe file name on every OS, never a Windows device name.</summary>
    internal static bool IsSafeId(string id) => IdPattern().IsMatch(id) && !DevicePattern().IsMatch(id);

    private static string? RequiredString(JsonElement root, string name, int number, string file, List<Diagnostic> problems)
    {
        if (!root.TryGetProperty(name, out JsonElement value))
        {
            problems.Add(Problem(file, number, $"The required property '{name}' is missing."));
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            problems.Add(Problem(file, number, $"'{name}' must be a string."));
            return null;
        }

        string text = value.GetString()!;
        if (text.Length == 0)
        {
            problems.Add(Problem(file, number, $"'{name}' must not be empty."));
            return null;
        }

        return text;
    }

    // A null reads as absent: the study tooling writes a PR without a description as null.
    private static string? OptionalString(JsonElement root, string name, int number, string file, List<Diagnostic> problems)
    {
        if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind == JsonValueKind.String)
            return value.GetString();
        problems.Add(Problem(file, number, $"'{name}' must be a string."));
        return null;
    }

    private static bool? OptionalBoolean(JsonElement root, string name, int number, string file, List<Diagnostic> problems)
    {
        if (!root.TryGetProperty(name, out JsonElement value) || value.ValueKind == JsonValueKind.Null)
            return null;
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return value.GetBoolean();
        problems.Add(Problem(file, number, $"'{name}' must be true or false."));
        return null;
    }

    private static Diagnostic Problem(string file, int? line, string message) =>
        DiagnosticCodes.Create(DiagnosticCodes.BatchManifestInvalid, message, file, line);

    private static (IReadOnlyList<BatchTuple>, IReadOnlyList<Diagnostic>) Fail(Diagnostic problem) => ([], [problem]);

    // \z, not $: $ also matches before a final "\n", which a JSON string can hold.
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9._-]{0,99}\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdPattern();

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\..*)?\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex DevicePattern();
}
