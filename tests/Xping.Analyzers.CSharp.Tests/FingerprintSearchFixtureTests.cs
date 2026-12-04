// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>
/// The <c>samples/fingerprints/</c> cases (Spec 033 §10.3): each folder committed into a throwaway
/// repo and searched with the C# reader, on the commit and on the working tree. They live here, not
/// in <c>Xping.Core.Tests</c>, because they need the real reader.
/// </summary>
public sealed class FingerprintSearchFixtureTests
{
    // §10.3's table, in its order.
    public static TheoryData<string> Cases { get; } =
    [
        "marker-kinds",
        "text-only",
        "prefix-value",
        "unrelated-files",
        "roles-and-case",
        "common-value",
        "other-languages",
        "skipped-files",
        "untracked",
    ];

    private static readonly string Root = RepositoryPaths.Combine("samples", "fingerprints");

    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    private static readonly ClassificationOptions Classification =
        new(AnalysisConfig.Default, new HashSet<string>(["csharp"], StringComparer.Ordinal));

    private static readonly IFingerprintMarkerReader[] Readers = [new CSharpFingerprintMarkerReader()];

    // A sample can't be named .gitignore: it would apply to this repo.
    private const string GitIgnoreSample = "gitignore";

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryFingerprintFixtureMatchesItsExpectedFile(string name)
    {
        string folder = Path.Combine(Root, name);
        string expectedPath = Path.Combine(folder, "expected.json");
        JsonObject expected = JsonNode.Parse(File.ReadAllText(expectedPath))!.AsObject();
        List<string> values = [.. expected["values"]!.AsArray().Select(v => v!.GetValue<string>())];
        HashSet<string> untracked = new(expected["untracked"]?.AsArray().Select(v => v!.GetValue<string>()) ?? [], StringComparer.Ordinal);

        using TempGitRepo repo = TempGitRepo.Init();
        foreach (string file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
            if (relative == "expected.json" || untracked.Contains(relative))
                continue;
            repo.WriteBytes(relative == GitIgnoreSample ? ".gitignore" : relative, File.ReadAllBytes(file));
        }

        foreach (JsonNode? generated in expected["generated"]?.AsArray() ?? [])
            Generate(repo, generated!.AsObject());

        string head = repo.Commit("fixture");
        foreach (string path in untracked)
            repo.WriteBytes(path, File.ReadAllBytes(Path.Combine(folder, path)));

        GitRunner git = new();
        JsonObject actual = expected.DeepClone().AsObject();
        actual.Remove("commit");
        actual.Remove("workingTree");
        actual["commit"] = Search(GitFingerprintSearch.ForCommit(git, repo.Root, head, Classification, Readers), values);
        actual["workingTree"] = Search(GitFingerprintSearch.ForWorkingTree(git, repo.Root, Classification, Readers), values);

        if (!JsonNode.DeepEquals(expected, actual))
        {
            // artifacts/ is ignored by git: review the file, then copy it over expected.json.
            string written = RepositoryPaths.Combine("artifacts", "fingerprints", name + ".json");
            Directory.CreateDirectory(Path.GetDirectoryName(written)!);
            File.WriteAllText(written, actual.ToJsonString(Indented) + "\n");
            Assert.Fail($"{name}: the search differs from expected.json. Actual output written to {written}.");
        }
    }

    [Fact]
    public void EveryFingerprintFolderTheSpecListsExists()
    {
        string[] folders = [.. Directory.GetDirectories(Root).Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal)];

        // The table in Spec 033 §10.3 names every folder in backticks in its first column.
        string spec = File.ReadAllText(RepositoryPaths.Combine("docs", "specs", "user-facing", "033-fingerprint-integrity.md"));
        string table = spec[spec.IndexOf("### 10.3", StringComparison.Ordinal)..spec.IndexOf("### 10.4", StringComparison.Ordinal)];
        string[] listed = [.. table.Split('\n')
            .Where(l => l.StartsWith("| `", StringComparison.Ordinal))
            .Select(l => l.Split('|')[1].Trim().Trim('`'))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(listed, folders);
        string[] cases = [.. Cases.Select(c => (string)c.Data).Order(StringComparer.Ordinal)];
        Assert.Equal(listed, cases);
    }

    // Prefetch all values in one lookup, as the CLI does, then ask for each.
    private static JsonObject Search(GitFingerprintSearch search, List<string> values)
    {
        search.Prefetch(values, CancellationToken.None);
        JsonObject uses = [];
        foreach (string value in values)
        {
            try
            {
                uses[value] = new JsonArray([.. search.Find(value, CancellationToken.None).Select(Use)]);
            }
            catch (FingerprintTooCommonException)
            {
                uses[value] = "tooCommon";
            }
        }

        return new JsonObject
        {
            ["filesParsed"] = search.FilesParsed,
            ["uses"] = uses,
        };
    }

    private static JsonObject Use(FingerprintUse use) => new()
    {
        ["path"] = use.Path,
        ["name"] = use.TestName,
        ["span"] = string.Create(CultureInfo.InvariantCulture, $"{use.Span.Line}:{use.Span.Column}-{use.Span.EndLine}:{use.Span.EndColumn}"),
        ["resolved"] = use.Resolved,
    };

    // `{n}` is the 1-based index, four digits. `binary` puts a NUL after the text; `padTo` grows the
    // file with a trailing comment to that many bytes.
    private static void Generate(TempGitRepo repo, JsonObject spec)
    {
        int count = spec["count"]?.GetValue<int>() ?? 1;
        string pathTemplate = spec["path"]!.GetValue<string>();
        string textTemplate = spec["text"]!.GetValue<string>();
        bool binary = spec["binary"]?.GetValue<bool>() ?? false;
        int padTo = spec["padTo"]?.GetValue<int>() ?? 0;
        for (int i = 1; i <= count; i++)
        {
            string n = i.ToString("D4", CultureInfo.InvariantCulture);
            StringBuilder text = new(textTemplate.Replace("{n}", n, StringComparison.Ordinal));
            int padding = padTo - text.Length - "// \n".Length;
            if (padding > 0)
                text.Append("// ").Append('x', padding).Append('\n');

            List<byte> bytes = [.. Encoding.UTF8.GetBytes(text.ToString())];
            if (binary)
                bytes.Add(0);
            repo.WriteBytes(pathTemplate.Replace("{n}", n, StringComparison.Ordinal), [.. bytes]);
        }
    }
}
