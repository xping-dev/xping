// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;
using static Xping.Core.Tests.Rerun.Reruns;

namespace Xping.Core.Tests.Rerun;

public sealed class RerunTemplateTests
{
    private static IReadOnlyList<string> Argv(string template, RerunTest? test = null) =>
        Only(Template(template, test ?? Test(displayName: "adds one item", file: "tests/Cart.cs"))).Argv;

    [Theory]
    [InlineData("run  {name}\t-x ", "run", "adds one item", "-x")]
    [InlineData("run 'a b' \"c d\" {fqn}", "run", "a b", "c d", Adds)]
    [InlineData("run '$'{method} a'b'\"c\"", "run", "$AddsItem", "abc")]
    [InlineData(@"run ""\""\\\n"" 'a\""' {fqn} c:\x", "run", @"""\\n", @"a\""", Adds, @"c:\x")]
    [InlineData("run {{{method}}} {{x}} }", "run", "{AddsItem}", "{x}", "}")]
    [InlineData("run '' {fqn}", "run", "", Adds)]
    [InlineData("run '&&' \"|\" ';' a&b '>x' '`' '$HOME' $1 x$ {fqn}", "run", "&&", "|", ";", "a&b", ">x", "`", "$HOME", "$1", "x$", Adds)]
    [InlineData("run '{method}'", "run", "AddsItem")]
    public void TemplateTokensAreSplitWithoutAShell(string template, params string[] expected) =>
        Assert.Equal(expected, Argv(template));

    [Fact]
    public void AValueWithSpacesStaysOneArgument() =>
        Assert.Equal(["run", "-t=a 'b' \"c\" {fqn} $X"], Argv("run -t={name}", Test(displayName: "a 'b' \"c\" {fqn} $X")));

    [Fact]
    public void RegexValuesAreEscaped() =>
        Assert.Equal(
            ["run", "-t", @"^\\\^\$\.\|\?\*\+\(\)\[\]\{\}\/ a-b$"],
            Argv("run -t ^{name:regex}$", Test(displayName: @"\^$.|?*+()[]{}/ a-b")));

    [Theory]
    [InlineData("run {name}")]
    [InlineData("run {fqn} {file}")]
    public void AMissingValueSkipsTheTest(string template)
    {
        RerunPlan plan = Template(template, Test());

        Assert.Empty(plan.Invocations);
        Assert.Equal([new RerunSkip("fqn:" + Adds, RerunSkipReason.NoValue)], plan.Skipped);
    }

    [Theory]
    [InlineData("run {class}")]
    [InlineData("run {method}")]
    public void ACustomNameHasNoClassOrMethod(string template)
    {
        Assert.Equal(RerunSkipReason.NoValue, Assert.Single(Template(template, Test("cart adds one item")).Skipped).Reason);
        Assert.Equal(RerunSkipReason.NoValue, Assert.Single(Template(template, Test("adds")).Skipped).Reason);
        Assert.Equal(RerunSkipReason.NoValue, Assert.Single(Template(template, Test("N.C.Loads appsettings.json")).Skipped).Reason);
    }

    [Fact]
    public void ClassAndMethodComeFromTheRunName() =>
        Assert.Equal(
            ["run", "N.F<System.Int32>", "Saves", "N.F<System.Int32>.Saves"],
            Argv("run {class} {method} {fqn}", Test("N.Base.Saves", concreteClass: "N.F<System.Int32>")));

    [Fact]
    public void WithoutResultsTheRunIsReadInPlace()
    {
        RerunTest[] tests = [Test("N.C.A"), Test("N.C.B")];

        Assert.All(Template("run {fqn}", tests).Invocations, i => Assert.Null(i.ResultsDirectory));
        Assert.Equal(["/r/1", "/r/2"], Template("run {fqn} {results}", tests).Invocations.Select(i => i.ResultsDirectory));
    }

    [Fact]
    public void EachTestIsItsOwnInvocation()
    {
        RerunPlan plan = Template("run {fqn} --out={results}", Test("N.C.B"), Test("N.C.A"));

        Assert.Equal(
            ["run N.C.A --out=/r/1", "run N.C.B --out=/r/2"], plan.Invocations.Select(i => string.Join(' ', i.Argv)));
        Assert.All(plan.Invocations, i => Assert.Equal(RerunScope.Test, i.Scope));
    }

    [Fact]
    public void TemplatesSkipIndistinctTests() =>
        Assert.Equal(
            [new RerunSkip("fqn:" + Adds, RerunSkipReason.Indistinct)],
            Template("run {fqn}", Test(indistinct: true)).Skipped);

    [Fact]
    public void ATestWhoseCommandIsTooLongIsSkipped() =>
        Assert.Equal(
            RerunSkipReason.TooLong,
            Assert.Single(Template("run {name}", Test(displayName: new string('x', 8000))).Skipped).Reason);

    [Theory]
    [InlineData("", "lib/test_x.py", "lib/test_x.py")]
    [InlineData("services/api", "services/api/tests/test_x.py", "tests/test_x.py")]
    [InlineData("services/api", "lib/test_x.py", "../../lib/test_x.py")]
    [InlineData("services/api", "services/web/x.ts", "../web/x.ts")]
    [InlineData("services/api", "services/api2/x.py", "../api2/x.py")]
    [InlineData("a/b", "a/b", "../b")]
    public void FileIsRelativeToTheWorkingDirectory(string directory, string file, string expected) =>
        Assert.Equal(
            ["run", expected],
            Only(Plan(["x"], [Test(file: file)], template: "run {file}", workingDirectory: directory)).Argv);

    [Theory]
    [InlineData("run \"{name}", "unbalanced quote")]
    [InlineData("run '{name}", "unbalanced quote")]
    [InlineData("run {name", "'{' without '}'")]
    [InlineData("run {}", "empty placeholder")]
    [InlineData("run {nme}", "unknown placeholder '{nme}'; use name, fqn, class, method, file or results")]
    [InlineData("run {name:rx}", "unknown modifier in '{name:rx}'; use {name:regex}")]
    [InlineData("run {results}", "no test placeholder")]
    [InlineData("npm test", "no test placeholder")]
    [InlineData("run {name} & x", "shell syntax '&'")]
    [InlineData("run {name} && x", "shell syntax '&&'")]
    [InlineData("run {name} | x", "shell syntax '|'")]
    [InlineData("run {name} || x", "shell syntax '||'")]
    [InlineData("run {name} |& x", "shell syntax '|&'")]
    [InlineData("run {name} ; x", "shell syntax ';'")]
    [InlineData("run {name} >out", "shell syntax '>'")]
    [InlineData("run {name} <in", "shell syntax '<'")]
    [InlineData("run {name} 1>out", "shell syntax '1>'")]
    [InlineData("run {name} 2>&1", "shell syntax '2>'")]
    [InlineData("run {name}&&x", "shell syntax '&&'")]
    [InlineData("run {name}||x", "shell syntax '||'")]
    [InlineData("run {name} `x`", "shell syntax '`'")]
    [InlineData("run {name} $(x)", "shell syntax '$('")]
    [InlineData("run {name} $HOME", "'$' is not expanded")]
    [InlineData("run {name} \"$HOME\"", "'$' is not expanded")]
    [InlineData("run {name} ${HOME}", "'$' is not expanded")]
    [InlineData("   ", "no program")]
    [InlineData("", "no program")]
    [InlineData("'' {name}", "no program")]
    public void TemplateErrors(string template, string error)
    {
        Assert.Contains(RerunTemplate.Validate(template), e => e.StartsWith(error, StringComparison.Ordinal));
        Assert.Equal(RerunUnavailableReason.InvalidTemplate, Template(template, Test()).Unavailable!.Reason);
    }

    [Theory]
    [InlineData("run x${method}")]
    [InlineData("run \"${method}\"")]
    public void DollarBeforeAPlaceholderIsAnError(string template)
    {
        Assert.StartsWith("'$' is not expanded", Assert.Single(RerunTemplate.Validate(template)), StringComparison.Ordinal);
        Assert.Empty(RerunTemplate.Validate("run x'$'{method}"));
    }

    [Fact]
    public void EveryErrorIsReportedOnce() =>
        Assert.Equal(3, RerunTemplate.Validate("run {a} {a} && x && y $A $B").Count);

    [Theory]
    [InlineData("npm test -- -t {name}")]
    [InlineData("pytest -k {name} --junitxml={results}/r.xml")]
    [InlineData("jest -t ^{name:regex}$")]
    public void ValidTemplatesHaveNoErrors(string template) => Assert.Empty(RerunTemplate.Validate(template));
}
