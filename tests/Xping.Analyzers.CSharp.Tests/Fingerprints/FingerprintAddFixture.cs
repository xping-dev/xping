// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Fingerprints;

/// <summary>
/// One <c>samples/fingerprint-add/</c> case run through the writer alone (Spec 042 §14.1): the
/// command's file selection, projects and encodings stood in for by the least that the cases need,
/// so the writer's output can be checked before the command exists.
/// </summary>
internal sealed class FingerprintAddFixture
{
    public static readonly string Root = RepositoryPaths.Combine("samples", "fingerprint-add");

    private static readonly ClassificationOptions Classification =
        new(AnalysisConfig.Default, new HashSet<string>(["csharp"], StringComparer.Ordinal));

    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private FingerprintAddFixture(string name, string tree, IReadOnlyList<FixtureFile> files)
    {
        Name = name;
        Tree = tree;
        Files = files;
    }

    public string Name { get; }

    public string Tree { get; }

    /// <summary>Every file of the tree, by path (ordinal).</summary>
    public IReadOnlyList<FixtureFile> Files { get; }

    public IEnumerable<FixtureFile> Planned => Files.Where(f => f.Plan is not null);

    /// <summary>The sequential generator's n-th value (1-based), as §14.1 gives it.</summary>
    public static string Value(int n) =>
        "00000000-0000-4000-8000-" + n.ToString("D12", CultureInfo.InvariantCulture);

    public static string Folder(string name, string tree) => Path.Combine(Root, name, tree);

    /// <summary>Plans and applies every test file in scope of the case's tree.</summary>
    public static FingerprintAddFixture Run(string name, string tree = "before")
    {
        string folder = Folder(name, tree);
        CSharpFingerprintWriter writer = new();
        List<string> paths = [.. Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];
        string[] given = Arguments(name);

        List<FixtureFile> files = [];
        int drawn = 0;
        foreach (string path in paths)
        {
            byte[] bytes = File.ReadAllBytes(Path.Combine(folder, path));
            if (!InScope(path, given))
            {
                files.Add(new FixtureFile(path, bytes, null, null, null));
                continue;
            }

            (string text, Encoding? encoding) = Decode(bytes);
            FingerprintPlan plan = writer.Plan(path, text, ProjectAttribute(writer, folder, path), CancellationToken.None);

            // §4.6: values in path order, then in each plan's order.
            List<string> values = [.. Enumerable.Range(drawn + 1, plan.ValuesNeeded).Select(Value)];
            drawn += plan.ValuesNeeded;
            string next = writer.Apply(plan, values);

            // §4.3: a file that can't be written back unchanged is planned, never written.
            byte[] written = encoding is null || ReferenceEquals(next, text) ? bytes : [.. encoding.GetPreamble(), .. encoding.GetBytes(next)];
            files.Add(new FixtureFile(path, bytes, plan, values, written) { Writable = encoding is not null });
        }

        return new FingerprintAddFixture(name, tree, files);
    }

    /// <summary>The decoded text of a file, as the command reads it.</summary>
    public static string Text(byte[] bytes) => Decode(bytes).Text;

    // The case's paths (§3); none means the whole tree.
    private static string[] Arguments(string name)
    {
        string file = Path.Combine(Root, name, "args.txt");
        return File.Exists(file)
            ? File.ReadAllText(file).Split((char[])[' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            : [];
    }

    // §4.3: a test file, in a language with a writer, equal to a given file or under a given directory.
    private static bool InScope(string path, string[] given) =>
        FileClassifier.LanguageOf(path) == "csharp"
        && FileClassifier.Classify(path, Classification) == FileRole.Test
        && (given.Length == 0 || given.Any(g => path == g || path.StartsWith(g.TrimEnd('/') + "/", StringComparison.Ordinal)));

    // §7.1 and §7.2, reduced: the nearest folder with a .csproj, its .cs files minus those of a
    // nested project, and exactly one accepted (namespace, name).
    private static AttributeClass? ProjectAttribute(CSharpFingerprintWriter writer, string root, string path)
    {
        string? project = ProjectOf(root, Path.GetDirectoryName(Path.Combine(root, path))!);
        if (project is null)
            return null;

        List<AttributeClass> accepted = [.. Directory.EnumerateFiles(project, "*.cs", SearchOption.AllDirectories)
            .Where(f => ProjectOf(root, Path.GetDirectoryName(f)!) == project)
            .Order(StringComparer.Ordinal)
            .SelectMany(f => writer.FindAttributeClasses(f, Decode(File.ReadAllBytes(f)).Text, CancellationToken.None))
            .Where(c => c.Accepted)
            .DistinctBy(c => (c.Namespace, c.Name))];
        return accepted.Count == 1 ? accepted[0] : null;
    }

    private static string? ProjectOf(string root, string directory)
    {
        for (string? dir = directory; dir is not null && dir.Length >= root.Length; dir = Path.GetDirectoryName(dir))
        {
            if (Directory.EnumerateFiles(dir, "*.csproj").Any())
                return dir;
        }

        return null;
    }

    // Spec 011 §7.4: the BOM, else UTF-8. The encoding is null when the text doesn't encode back to
    // the same bytes; the text is then the lossy decode.
    private static (string Text, Encoding? Encoding) Decode(byte[] bytes)
    {
        Encoding? encoding = bytes switch
        {
            [0xEF, 0xBB, 0xBF, ..] => new UTF8Encoding(encoderShouldEmitUTF8Identifier: true, throwOnInvalidBytes: true),
            [0xFF, 0xFE, ..] => new UnicodeEncoding(bigEndian: false, byteOrderMark: true, throwOnInvalidBytes: true),
            [0xFE, 0xFF, ..] => new UnicodeEncoding(bigEndian: true, byteOrderMark: true, throwOnInvalidBytes: true),
            _ => null,
        };
        int preamble = encoding?.GetPreamble().Length ?? 0;
        encoding ??= StrictUtf8;
        try
        {
            return (encoding.GetString(bytes, preamble, bytes.Length - preamble), encoding);
        }
        catch (DecoderFallbackException)
        {
            return (Encoding.UTF8.GetString(bytes, preamble, bytes.Length - preamble), null);
        }
    }
}

/// <summary>One file of a case's tree.</summary>
/// <param name="Path">The path in the tree, with <c>/</c>.</param>
/// <param name="Bytes">The file as it is in the tree.</param>
/// <param name="Plan">Its plan; null for a file out of scope.</param>
/// <param name="Values">The values it was given, in order.</param>
/// <param name="Written">The bytes the writer gives it; null for a file out of scope.</param>
internal sealed record FixtureFile(string Path, byte[] Bytes, FingerprintPlan? Plan, IReadOnlyList<string>? Values, byte[]? Written)
{
    /// <summary>Whether its text encodes back to its bytes (§4.3); false for a file out of scope.</summary>
    public bool Writable { get; init; }

    public byte[] Expected => Written ?? Bytes;

    public bool Changed => Written is not null && !Written.AsSpan().SequenceEqual(Bytes);
}
