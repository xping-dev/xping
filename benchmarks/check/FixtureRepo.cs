// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Xml;
using Xping.History.Tests.Size;

namespace Xping.Benchmarks.Check;

/// <summary>What <see cref="FixtureRepo.CreateAsync"/> built.</summary>
/// <param name="Repo">The repository; <c>xping check</c> runs in it.</param>
/// <param name="BaseSha">M: the PR's merge base, passed as <c>--base</c>.</param>
/// <param name="HeadSha">H: the PR's head, checked out.</param>
/// <param name="Results">The JUnit file, repo-relative.</param>
/// <param name="Tests">Test methods at the head.</param>
/// <param name="ChangedTestFiles">Test files the PR changes.</param>
/// <param name="ChangedProductionFiles">Production files the PR changes.</param>
/// <param name="HistoryTip">The commit of <c>refs/remotes/origin/xping-history</c>; null without history.</param>
internal sealed record FixtureInfo(
    string Repo, string BaseSha, string HeadSha, string Results, int Tests, int ChangedTestFiles, int ChangedProductionFiles, string? HistoryTip)
{
    /// <summary>Lines for <c>$GITHUB_ENV</c>, also written to <c>fixture.env</c>.</summary>
    public string Env() => string.Create(CultureInfo.InvariantCulture, $"REPO={Repo}\nBASE_SHA={BaseSha}\nRESULTS_FILE={Results}\n");

    public string Describe() => string.Create(
        CultureInfo.InvariantCulture,
        $"repo {Repo}\nbase {BaseSha}\nhead {HeadSha}\nresults {Results}\ntests {Tests}\nchanged files {ChangedTestFiles + ChangedProductionFiles} ({ChangedTestFiles} tests)\nhistory {HistoryTip ?? "none"}");
}

/// <summary>
/// Spec 038 §12.3's fixture, Q24's typical PR: a C# repository whose 5 000 xUnit tests are the size
/// generator's own keys (so the history has entries for them), a PR of 40 files of which 15 are tests,
/// and JUnit results for the head, so the identity scan runs. Deterministic: no clock, no random.
/// </summary>
internal static class FixtureRepo
{
    public const int Tests = 5000;
    public const int ChangedTestFiles = 15;
    public const int ChangedFiles = 40;
    public const string ResultsPath = "TestResults/junit.xml";
    private const string HistoryRef = "refs/remotes/origin/xping-history";

    private static readonly string[] Identity = ["-c", "user.name=Xping Benchmark", "-c", "user.email=benchmark@example.invalid"];

    // The generator's seed (HistorySizeGenerator), so the fixture's tests are the history's.
    private const ulong PopulationSeed = 6;

    private enum Shape
    {
        Fact,
        Theory,
        Async,
        Timeout,
        Throws,
    }

    private enum Change
    {
        None,
        DropAssertion,
        Skip,
        ChangeExpected,
        Rename,
        LoosenTimeout,
        AddTest,
    }

    public static async Task<FixtureInfo> CreateAsync(string root, string? history, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(root);
        string repo = Path.Combine(root, "repo");
        var git = new GitCli(root);
        TestClass[] classes = Classes();

        // The PR: 15 test files, each with one change, and 25 production files, spread over the areas.
        var changedTests = new Dictionary<int, Change>();
        Change[] kinds = [Change.DropAssertion, Change.Skip, Change.ChangeExpected, Change.Rename, Change.LoosenTimeout, Change.AddTest];
        for (int j = 0; j < ChangedTestFiles; j++)
            changedTests[(j * classes.Length / ChangedTestFiles) + 1] = kinds[j % kinds.Length];

        var changedProduction = new HashSet<int>();
        for (int j = 0; j < ChangedFiles - ChangedTestFiles; j++)
            changedProduction.Add((j * classes.Length / (ChangedFiles - ChangedTestFiles)) + 3);

        // A few failures for the history's failing-test lookups: two in changed files, one elsewhere.
        int[] changedIndexes = [.. changedTests.Keys.Order()];
        var failing = new HashSet<string>(StringComparer.Ordinal)
        {
            classes[changedIndexes[0]].Methods[^1].Key,
            classes[changedIndexes[5]].Methods[^1].Key,
            classes[(classes.Length / 2) + 7].Methods[0].Key,
        };

        await git.RunAsync(["init", "-q", "-b", "main", repo], cancellationToken);
        await WriteFileAsync(repo, ".gitignore", "bin/\nobj/\nTestResults/\n", cancellationToken);
        await WriteFileAsync(repo, "README.md", "# Acme Shop\n\nThe benchmark fixture of Spec 038 §12.3.\n", cancellationToken);
        foreach (string area in classes.Select(c => c.Area).Distinct(StringComparer.Ordinal))
        {
            await WriteFileAsync(repo, $"src/Acme.Shop.{area}/Acme.Shop.{area}.csproj", ProductionProject(), cancellationToken);
            await WriteFileAsync(repo, $"tests/Acme.Shop.{area}.Tests/Acme.Shop.{area}.Tests.csproj", TestProject(area), cancellationToken);
        }

        foreach (TestClass cls in classes)
        {
            await WriteFileAsync(repo, cls.ProductionPath, Production(cls, changed: false), cancellationToken);
            await WriteFileAsync(repo, cls.TestPath, TestFile(cls, Change.None), cancellationToken);
        }

        await RunAsync(git, repo, ["add", "-A"], cancellationToken);
        await RunAsync(git, repo, [.. Identity, "commit", "-q", "-m", "Base"], cancellationToken);
        string baseSha = await TextAsync(git, repo, ["rev-parse", "HEAD"], cancellationToken);
        await RunAsync(git, repo, ["update-ref", "refs/remotes/origin/main", baseSha], cancellationToken);
        await RunAsync(git, repo, ["symbolic-ref", "refs/remotes/origin/HEAD", "refs/remotes/origin/main"], cancellationToken);

        await RunAsync(git, repo, ["checkout", "-q", "-b", "feature/discounts"], cancellationToken);
        foreach ((int index, Change change) in changedTests)
            await WriteFileAsync(repo, classes[index].TestPath, TestFile(classes[index], change), cancellationToken);
        foreach (int index in changedProduction)
            await WriteFileAsync(repo, classes[index].ProductionPath, Production(classes[index], changed: true), cancellationToken);

        await RunAsync(git, repo, ["add", "-A"], cancellationToken);
        await RunAsync(git, repo, [.. Identity, "commit", "-q", "-m", "Rework discounts"], cancellationToken);
        string headSha = await TextAsync(git, repo, ["rev-parse", "HEAD"], cancellationToken);
        string changedPaths = await TextAsync(git, repo, ["diff", "--name-only", baseSha, headSha], cancellationToken);
        int changedFiles = changedPaths.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length;
        if (changedFiles != ChangedFiles)
            throw new InvalidOperationException(string.Create(CultureInfo.InvariantCulture, $"The PR changes {changedFiles} files, not {ChangedFiles}."));

        string? historyTip = history is null ? null : await AddHistoryAsync(git, repo, history, cancellationToken);

        int tests = await WriteJUnitAsync(Path.Combine(repo, ResultsPath), classes, changedTests, failing, cancellationToken);
        var info = new FixtureInfo(repo, baseSha, headSha, ResultsPath, tests, ChangedTestFiles, ChangedFiles - ChangedTestFiles, historyTip);
        await File.WriteAllTextAsync(Path.Combine(root, "fixture.env"), info.Env(), cancellationToken);
        return info;
    }

    /// <summary>
    /// The history tip as <c>refs/remotes/origin/xping-history</c>, as a CI fetch would leave it, in the
    /// repository's own pack. A parentless commit of the tip's tree: the size generator's depth-1 clone
    /// is shallow, and the fixture must not be (a shallow checkout reads differently). The reader
    /// (Spec 026 §5.5) only lists and reads the tip's tree.
    /// </summary>
    private static async Task<string> AddHistoryAsync(GitCli git, string repo, string history, CancellationToken cancellationToken)
    {
        string tree = await git.TextAsync(["-C", history, "rev-parse", "refs/heads/" + HistorySizeGenerator.Branch + "^{tree}"], cancellationToken);
        string alternates = Path.Combine(repo, ".git", "objects", "info", "alternates");
        await File.WriteAllTextAsync(alternates, Path.Combine(history, "objects") + "\n", cancellationToken);

        string tip = await TextAsync(git, repo, [.. Identity, "commit-tree", tree, "-m", "History tip"], cancellationToken);
        await RunAsync(git, repo, ["update-ref", HistoryRef, tip], cancellationToken);

        // Without -l, repack copies what the alternate lends; then the repository stands alone.
        await RunAsync(git, repo, ["repack", "-a", "-d", "-q"], cancellationToken);
        File.Delete(alternates);
        await RunAsync(git, repo, ["fsck", "--connectivity-only", "--no-progress"], cancellationToken);
        return tip;
    }

    private static TestClass[] Classes()
    {
        var population = new TestPopulation(Tests, PopulationSeed);
        return
        [
            .. population.Keys
                .Select((key, index) => (Key: key, Index: index))
                .GroupBy(t => t.Key[..t.Key.LastIndexOf('.')], StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => TestClass.From(g.Key, [.. g.Select(t => new TestMethod(t.Key, t.Index))])),
        ];
    }

    private static string ProductionProject() => """
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
          </PropertyGroup>
        </Project>

        """;

    private static string TestProject(string area) => $"""
        <Project Sdk="Microsoft.NET.Sdk">
          <PropertyGroup>
            <TargetFramework>net10.0</TargetFramework>
            <Nullable>enable</Nullable>
            <ImplicitUsings>enable</ImplicitUsings>
            <OutputType>Exe</OutputType>
          </PropertyGroup>
          <ItemGroup>
            <PackageReference Include="xunit.v3" Version="3.2.0" />
            <PackageReference Include="JunitXml.TestLogger" Version="8.1.0" />
          </ItemGroup>
          <ItemGroup>
            <ProjectReference Include="..\..\src\Acme.Shop.{area}\Acme.Shop.{area}.csproj" />
          </ItemGroup>
        </Project>

        """;

    private static string Production(TestClass cls, bool changed)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"namespace Acme.Shop.{cls.Area};\n\n");
        text.Append(CultureInfo.InvariantCulture, $"/// <summary>{cls.Area} operations used by <c>{cls.Name}</c>.</summary>\n");
        text.Append(CultureInfo.InvariantCulture, $"public sealed class {cls.ProductionName}\n{{\n");
        text.Append("    private readonly Dictionary<int, int> _cache = [];\n");
        foreach (TestMethod method in cls.Methods)
        {
            int offset = method.Offset + (changed ? 1 : 0);
            text.Append(CultureInfo.InvariantCulture, $$"""

                    /// <summary>Scales <paramref name="value"/> for {{method.Name}}.</summary>
                    public int {{method.Name}}(int value)
                    {
                        ArgumentOutOfRangeException.ThrowIfNegative(value);
                        if (_cache.TryGetValue(value, out int cached))
                            return cached;

                        int result = (value * {{method.Factor}}) + {{offset}};
                        _cache[value] = result;
                        return result;
                    }

                """);
        }

        if (changed)
        {
            text.Append("""

                    /// <summary>The sum of several values, for the new discount rules.</summary>
                    public static int Total(params int[] values) => values.Sum();

                """);
        }

        text.Append("}\n");
        return text.ToString();
    }

    private static string TestFile(TestClass cls, Change change)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"using Acme.Shop.{cls.Area};\nusing Xunit;\n\nnamespace {cls.Namespace};\n\n");
        text.Append(CultureInfo.InvariantCulture, $"public sealed class {cls.Name}\n{{\n");
        (int target, Change applied) = Target(cls, change);
        for (int i = 0; i < cls.Methods.Count; i++)
        {
            if (i > 0)
                text.Append('\n');
            AppendTest(text, cls, cls.Methods[i], i == target ? applied : Change.None);
        }

        if (change == Change.AddTest)
        {
            text.Append('\n');
            AppendTest(text, cls, cls.Added, Change.None);
        }

        text.Append("}\n");
        return text.ToString();
    }

    /// <summary>
    /// The method a file's change applies to: the first, except that a timeout is loosened on the first
    /// test that has one, and becomes a changed expectation in a file without any.
    /// </summary>
    private static (int Index, Change Change) Target(TestClass cls, Change change)
    {
        if (change == Change.AddTest)
            return (-1, Change.None);
        if (change != Change.LoosenTimeout)
            return (0, change);

        for (int i = 0; i < cls.Methods.Count; i++)
        {
            if (cls.Methods[i].Shape is Shape.Async or Shape.Timeout)
                return (i, change);
        }

        return (0, Change.ChangeExpected);
    }

    private static void AppendTest(StringBuilder text, TestClass cls, TestMethod method, Change change)
    {
        string name = method.NameAfter(change);
        int expected = (method.Argument * method.Factor) + method.Offset + (change == Change.ChangeExpected ? 1 : 0);
        string skip = change == Change.Skip ? "(Skip = \"Flaky on CI, see #482\")" : string.Empty;
        string equal = change == Change.DropAssertion ? string.Empty : $"\n        Assert.Equal({expected}, result);";
        switch (method.Shape)
        {
            case Shape.Theory:
                string check = change == Change.DropAssertion
                    ? $"_ = service.{method.Name}(value);"
                    : $"Assert.Equal((value * {method.Factor}) + {method.Offset}{(change == Change.ChangeExpected ? " + 1" : string.Empty)}, service.{method.Name}(value));";
                text.Append(CultureInfo.InvariantCulture, $$"""
                        [Theory{{skip}}]
                        [InlineData({{method.Argument}})]
                        public void {{name}}(int value)
                        {
                            var service = new {{cls.ProductionName}}();

                            {{check}}
                        }

                    """);
                break;

            case Shape.Async:
                int seconds = change == Change.LoosenTimeout ? 30 : 2;
                text.Append(CultureInfo.InvariantCulture, $$"""
                        [Fact{{skip}}]
                        public async Task {{name}}()
                        {
                            var service = new {{cls.ProductionName}}();
                            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds({{seconds}}));

                            int result = await Task.Run(() => service.{{method.Name}}({{method.Argument}}), cts.Token);
                    {{equal}}
                        }

                    """);
                break;

            case Shape.Timeout:
                int timeout = change == Change.LoosenTimeout ? 20_000 : 2_000;
                string attribute = change == Change.Skip ? $"Fact(Timeout = {timeout}, Skip = \"Flaky on CI, see #482\")" : $"Fact(Timeout = {timeout})";
                text.Append(CultureInfo.InvariantCulture, $$"""
                        [{{attribute}}]
                        public async Task {{name}}()
                        {
                            var service = new {{cls.ProductionName}}();

                            int result = await Task.Run(() => service.{{method.Name}}({{method.Argument}}), TestContext.Current.CancellationToken);
                    {{equal}}
                            Assert.InRange(result, 0, int.MaxValue);
                        }

                    """);
                break;

            case Shape.Throws:
                string type = change == Change.ChangeExpected ? "ArgumentException" : "ArgumentOutOfRangeException";
                string param = change == Change.DropAssertion ? string.Empty : "\n        Assert.Equal(\"value\", error.ParamName);";
                text.Append(CultureInfo.InvariantCulture, $$"""
                        [Fact{{skip}}]
                        public void {{name}}()
                        {
                            var service = new {{cls.ProductionName}}();

                            var error = Assert.ThrowsAny<{{type}}>(() => service.{{method.Name}}(-1));
                    {{param}}
                        }

                    """);
                break;

            default:
                text.Append(CultureInfo.InvariantCulture, $$"""
                        [Fact{{skip}}]
                        public void {{name}}()
                        {
                            var service = new {{cls.ProductionName}}();

                            int result = service.{{method.Name}}({{method.Argument}});
                    {{equal}}
                            Assert.InRange(result, 0, int.MaxValue);
                        }

                    """);
                break;
        }
    }

    /// <summary>The head's results, as JunitXml.TestLogger writes them: one suite per test project.</summary>
    private static async Task<int> WriteJUnitAsync(
        string path, TestClass[] classes, Dictionary<int, Change> changes, HashSet<string> failing, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false), Async = true };
        int count = 0;
        await using var stream = File.Create(path);
        await using (var xml = XmlWriter.Create(stream, settings))
        {
            await xml.WriteStartDocumentAsync();
            await xml.WriteStartElementAsync(null, "testsuites", null);
            foreach (IGrouping<string, (TestClass Class, int Index)> area in classes.Select((c, i) => (Class: c, Index: i)).GroupBy(c => c.Class.Area, StringComparer.Ordinal))
            {
                var cases = new List<(TestClass Class, TestMethod Method, Change Change)>();
                foreach ((TestClass cls, int index) in area)
                {
                    Change change = changes.GetValueOrDefault(index, Change.None);
                    (int target, Change applied) = Target(cls, change);
                    for (int i = 0; i < cls.Methods.Count; i++)
                        cases.Add((cls, cls.Methods[i], i == target ? applied : Change.None));
                    if (change == Change.AddTest)
                        cases.Add((cls, cls.Added, Change.None));
                }

                await xml.WriteStartElementAsync(null, "testsuite", null);
                await xml.WriteAttributeStringAsync(null, "name", null, $"Acme.Shop.{area.Key}.Tests.dll");
                await xml.WriteAttributeStringAsync(null, "tests", null, Invariant(cases.Count));
                await xml.WriteAttributeStringAsync(null, "skipped", null, Invariant(cases.Count(c => c.Change == Change.Skip)));
                await xml.WriteAttributeStringAsync(null, "failures", null, Invariant(cases.Count(c => failing.Contains(c.Method.Key))));
                await xml.WriteAttributeStringAsync(null, "errors", null, "0");
                await xml.WriteAttributeStringAsync(null, "hostname", null, "runner");
                foreach ((TestClass cls, TestMethod method, Change change) in cases)
                {
                    string name = method.NameAfter(change);
                    await xml.WriteStartElementAsync(null, "testcase", null);
                    await xml.WriteAttributeStringAsync(null, "classname", null, cls.Namespace + "." + cls.Name);
                    await xml.WriteAttributeStringAsync(null, "name", null, method.Shape == Shape.Theory ? $"{name}(value: {Invariant(method.Argument)})" : name);
                    await xml.WriteAttributeStringAsync(null, "time", null, (method.Seconds).ToString("0.0000000", CultureInfo.InvariantCulture));
                    if (change == Change.Skip)
                    {
                        await xml.WriteElementStringAsync(null, "skipped", null, string.Empty);
                    }
                    else if (failing.Contains(method.Key))
                    {
                        await xml.WriteStartElementAsync(null, "failure", null);
                        await xml.WriteAttributeStringAsync(null, "type", null, "failure");
                        await xml.WriteAttributeStringAsync(null, "message", null, "Assert.Equal() Failure: Values differ\nExpected: 42\nActual:   41");
                        await xml.WriteStringAsync(
                            $"at {cls.Namespace}.{cls.Name}.{name}() in /home/runner/work/acme/acme/{cls.TestPath}:line 12\n"
                            + "   at System.Reflection.MethodBaseInvoker.InterpretedInvoke_Method(Object obj, IntPtr* args)");
                        await xml.WriteEndElementAsync();
                    }

                    await xml.WriteEndElementAsync();
                    count++;
                }

                await xml.WriteEndElementAsync();
            }

            await xml.WriteEndElementAsync();
            await xml.WriteEndDocumentAsync();
        }

        return count;
    }

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static async Task WriteFileAsync(string repo, string path, string content, CancellationToken cancellationToken)
    {
        string full = Path.Combine([repo, .. path.Split('/')]);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await File.WriteAllTextAsync(full, content, new UTF8Encoding(false), cancellationToken);
    }

    private static Task<byte[]> RunAsync(GitCli git, string repo, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        git.RunAsync(["-C", repo, .. arguments], cancellationToken);

    private static Task<string> TextAsync(GitCli git, string repo, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        git.TextAsync(["-C", repo, .. arguments], cancellationToken);

    /// <summary>A stable mix of an index, for the test shapes and numbers.</summary>
    private static uint Mix(int index)
    {
        uint x = (uint)index * 2654435761u;
        x ^= x >> 15;
        return x * 2246822519u;
    }

    /// <summary>One test class and its production class, one file each.</summary>
    private sealed record TestClass(string Area, string Namespace, string Name, string ProductionName, IReadOnlyList<TestMethod> Methods)
    {
        public string TestPath => $"tests/Acme.Shop.{Area}.Tests/{Name}.cs";

        public string ProductionPath => $"src/Acme.Shop.{Area}/{ProductionName}.cs";

        /// <summary>The test a PR adds (<see cref="Change.AddTest"/>): a new key, with no history.</summary>
        public TestMethod Added => Methods[0] with { Key = $"fqn:{Namespace}.{Name}.{Methods[0].Name}Twice", Shape = Shape.Fact };

        // "Acme.Shop.Checkout.Tests.CheckoutServiceTests000" from the population's keys.
        public static TestClass From(string fqn, IReadOnlyList<TestMethod> methods)
        {
            string type = fqn["fqn:".Length..];
            int dot = type.LastIndexOf('.');
            string ns = type[..dot];
            string name = type[(dot + 1)..];
            string area = ns.Split('.')[2];
            return new TestClass(area, ns, name, name.Replace("ServiceTests", "Service", StringComparison.Ordinal), methods);
        }
    }

    /// <summary>One test method, its shape and numbers fixed by its index in the population.</summary>
    private sealed record TestMethod(string Key, int Index)
    {
        public Shape Shape { get; init; } = (Mix(Index) % 10) switch
        {
            5 => Shape.Theory,
            6 => Shape.Async,
            7 => Shape.Timeout,
            8 => Shape.Throws,
            _ => Shape.Fact,
        };

        public string Name => Key[(Key.LastIndexOf('.') + 1)..];

        public int Factor => (int)(Mix(Index) % 7) + 2;

        public int Offset => (int)(Mix(Index + 1) % 50);

        public int Argument => (int)(Mix(Index + 2) % 20) + 1;

        public double Seconds => ((Mix(Index + 3) % 900) + 1) / 1000.0;

        public string NameAfter(Change change) => change == Change.Rename ? Name + "WhenDiscounted" : Name;
    }
}
