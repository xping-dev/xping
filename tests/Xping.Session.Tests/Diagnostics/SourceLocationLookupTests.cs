// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using Xping.Session.Diagnostics;

namespace Xping.Session.Tests.Diagnostics;

/// <summary>
/// Covers reading a method's declaration site out of the Portable PDB.
/// </summary>
/// <remarks>
/// <para>
/// These tests read this assembly's own symbols and reflect over the methods in this very file, so
/// they exercise the real thing rather than a fixture: if the PDB walk is wrong, or a compiler shape
/// like an async state machine is not followed, these fail. The trade is that the expected line
/// numbers are the ones written in this file, so <b>moving a probe method changes its answer</b> —
/// which is why each is asserted against a marker captured next to its own body rather than a
/// hard-coded constant.
/// </para>
/// <para>
/// The line a PDB reports is the body's opening brace, so every probe declares its marker as the
/// first thing inside the body and the assertions compare against that.
/// </para>
/// </remarks>
public sealed class SourceLocationLookupTests
{
    private const string ThisFile = "SourceLocationLookupTests.cs";

    private const BindingFlags Probes = BindingFlags.NonPublic | BindingFlags.Static;

    // ---------------------------------------------------------------------------
    // Of
    // ---------------------------------------------------------------------------

    [Fact]
    public void ANullMethodResolvesToNothingRatherThanThrowing()
    {
        (string? file, int? line) = SourceLocationLookup.Of(null);

        Assert.Null(file);
        Assert.Null(line);
    }

    [Fact]
    public void AnOrdinaryMethodResolvesToTheFileItIsDeclaredIn()
    {
        (string? file, int? line) = Of(nameof(SyncProbe));

        Assert.NotNull(file);
        Assert.EndsWith(ThisFile, file, StringComparison.Ordinal);
        AssertBodyStart(line, SyncProbe());
    }

    /// <summary>
    /// The state-machine redirect. Without it an async method's kickoff carries only hidden
    /// sequence points and this resolves to nothing — which would lose exactly the tests most
    /// likely to be worth locating.
    /// </summary>
    [Fact]
    public async Task AnAsyncMethodResolvesToItsOwnBodyAndNotItsStateMachine()
    {
        (string? file, int? line) = Of(nameof(AsyncProbe));

        Assert.NotNull(file);
        Assert.EndsWith(ThisFile, file, StringComparison.Ordinal);
        AssertBodyStart(line, await AsyncProbe());
    }

    [Fact]
    public void AnIteratorMethodResolvesToItsOwnBody()
    {
        (string? file, int? line) = Of(nameof(IteratorProbe));

        Assert.NotNull(file);
        Assert.EndsWith(ThisFile, file, StringComparison.Ordinal);
        AssertBodyStart(line, IteratorProbe().First());
    }

    [Fact]
    public void AGenericMethodResolvesToItsOwnBody()
    {
        (string? file, int? line) = Of(nameof(GenericProbe));

        Assert.NotNull(file);
        Assert.EndsWith(ThisFile, file, StringComparison.Ordinal);
        AssertBodyStart(line, GenericProbe<string>());
    }

    [Fact]
    public void AMethodOnANestedTypeResolvesToItsOwnBody()
    {
        MethodInfo method = typeof(Nested).GetMethod(nameof(Nested.Probe))!;

        (string? file, int? line) = SourceLocationLookup.Of(method);

        Assert.NotNull(file);
        Assert.EndsWith(ThisFile, file, StringComparison.Ordinal);
        AssertBodyStart(line, Nested.Probe());
    }

    /// <summary>
    /// A dynamic method belongs to an anonymous assembly with no location, so there is no file to
    /// look beside and the lookup stops before it reads anything.
    /// </summary>
    [Fact]
    public void AMethodWithNoMetadataResolvesToNothingRatherThanThrowing()
    {
        var dynamic = new DynamicMethod("Probe", typeof(void), Type.EmptyTypes);
        ILGenerator il = dynamic.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Ret);

        (string? file, int? line) = SourceLocationLookup.Of(dynamic);

        Assert.Null(file);
        Assert.Null(line);
    }

    /// <summary>
    /// The same shape, but reaching further in: a dynamic method anchored to a real module resolves
    /// to an assembly that <i>does</i> have symbols, so the PDB opens and the failure happens at the
    /// metadata read instead.
    /// </summary>
    /// <remarks>
    /// This is what the blanket <c>catch</c> in the resolver is for, and the only test that reaches
    /// it. <c>MetadataToken</c> throws <see cref="InvalidOperationException"/> for a method that was
    /// never written to metadata — a shape mocking and proxy libraries emit routinely — and a test
    /// run must not end because the SDK went looking for a line number.
    /// </remarks>
    [Fact]
    public void AMethodWithoutATokenInAnAssemblyThatHasSymbolsStillResolvesToNothing()
    {
        var dynamic = new DynamicMethod(
            "Probe", typeof(void), Type.EmptyTypes, typeof(SourceLocationLookupTests).Module);
        ILGenerator il = dynamic.GetILGenerator();
        il.Emit(System.Reflection.Emit.OpCodes.Ret);

        // The premise: this method's assembly is the one these tests read symbols from all through
        // this file, so the lookup gets past the "no PDB" exit and into the read itself.
        Assert.NotEqual(string.Empty, dynamic.Module.Assembly.Location);
        Assert.Throws<InvalidOperationException>(() => dynamic.MetadataToken);

        (string? file, int? line) = SourceLocationLookup.Of(dynamic);

        Assert.Null(file);
        Assert.Null(line);
    }

    [Fact]
    public void RepeatedLookupsOfOneMethodAgree()
    {
        Assert.Equal(Of(nameof(SyncProbe)), Of(nameof(SyncProbe)));
    }

    /// <summary>
    /// A parallelised suite resolves many methods at once against one shared PDB reader, which is
    /// the condition this runs under in practice.
    /// </summary>
    [Fact]
    public void ConcurrentLookupsAgreeWithSequentialOnes()
    {
        MethodInfo[] methods =
        [
            typeof(SourceLocationLookupTests).GetMethod(nameof(SyncProbe), Probes)!,
            typeof(SourceLocationLookupTests).GetMethod(nameof(AsyncProbe), Probes)!,
            typeof(SourceLocationLookupTests).GetMethod(nameof(IteratorProbe), Probes)!,
            typeof(SourceLocationLookupTests).GetMethod(nameof(GenericProbe), Probes)!
        ];

        (string?, int?)[] expected = methods.Select(SourceLocationLookup.Of).ToArray();

        var actual = new (string?, int?)[methods.Length * 32];
        Parallel.For(0, actual.Length, i => actual[i] = SourceLocationLookup.Of(methods[i % methods.Length]));

        for (int i = 0; i < actual.Length; i++)
            Assert.Equal(expected[i % methods.Length], actual[i]);
    }

    // ---------------------------------------------------------------------------
    // Nothing to read
    // ---------------------------------------------------------------------------

    /// <summary>
    /// The documented <c>DebugType=none</c> behaviour, exercised against a real assembly that ships
    /// without symbols rather than by rebuilding one.
    /// </summary>
    /// <remarks>
    /// The shared framework has no <c>.pdb</c> beside it, so a BCL method takes the same path a test
    /// assembly built without symbols would: the PDB never opens, and the location is absent instead
    /// of the run being disturbed. This is the case a user hits by building with
    /// <c>DebugType=none</c>, and it is the one the report has to survive.
    /// </remarks>
    [Fact]
    public void AMethodInAnAssemblyWithNoSymbolsResolvesToNothing()
    {
        (string? file, int? line) = SourceLocationLookup.Of(typeof(object).GetMethod(nameof(ToString)));

        Assert.Null(file);
        Assert.Null(line);
    }

    /// <summary>
    /// A method with no body has a metadata token but no sequence points, so the lookup reaches the
    /// PDB and finds nothing there — a different path from having no PDB at all.
    /// </summary>
    [Fact]
    public void AMethodWithNoBodyResolvesToNothing()
    {
        (string? file, int? line) = SourceLocationLookup.Of(
            typeof(Bodyless).GetMethod(nameof(Bodyless.Declared)));

        Assert.Null(file);
        Assert.Null(line);
    }

    // ---------------------------------------------------------------------------
    // Path shape
    // ---------------------------------------------------------------------------

    /// <summary>
    /// The path is what a reader acts on, so it must not carry the layout of whichever machine
    /// compiled the assembly.
    /// </summary>
    [Fact]
    public void ThePathIsRepositoryRelativeAndUsesForwardSlashes()
    {
        (string? file, _) = Of(nameof(SyncProbe));

        Assert.NotNull(file);
        Assert.DoesNotContain('\\', file);
        Assert.False(Path.IsPathRooted(file), $"Expected a repository-relative path, got '{file}'.");
        Assert.StartsWith("tests/Xping.Session.Tests/", file, StringComparison.Ordinal);
    }

    // ---------------------------------------------------------------------------
    // Relativize
    // ---------------------------------------------------------------------------

    /// <summary>
    /// The deterministic root is the one case that survives the assembly being built somewhere other
    /// than where it runs, since every other route probes the filesystem.
    /// </summary>
    [Fact]
    public void ADeterministicBuildPathIsStrippedToItsRepositoryRelativePart()
    {
        Assert.Equal(
            "tests/Cart/CartTests.cs",
            SourceLocationLookup.Relativize("/_/tests/Cart/CartTests.cs", repositoryRoot: null));
    }

    [Fact]
    public void APathUnderTheRepositoryRootIsMadeRelativeToIt()
    {
        Assert.Equal(
            "tests/Cart/CartTests.cs",
            SourceLocationLookup.Relativize("/build/shop/tests/Cart/CartTests.cs", "/build/shop"));
    }

    [Fact]
    public void AWindowsPathIsMadeRelativeAndNormalized()
    {
        Assert.Equal(
            "tests/Cart/CartTests.cs",
            SourceLocationLookup.Relativize(@"C:\build\shop\tests\Cart\CartTests.cs", @"C:\build\shop"));
    }

    /// <summary>
    /// A path built on another machine has no root to hang off. It is reported verbatim rather than
    /// dropped: an absolute path a reader has to translate still beats no location at all.
    /// </summary>
    [Fact]
    public void APathOutsideAnyKnownRootIsKeptVerbatim()
    {
        Assert.Equal(
            "/elsewhere/agent/work/CartTests.cs",
            SourceLocationLookup.Relativize("/elsewhere/agent/work/CartTests.cs", "/build/shop"));
    }

    [Fact]
    public void AnEmptyPathIsReturnedUnchanged()
    {
        Assert.Equal(string.Empty, SourceLocationLookup.Relativize(string.Empty, repositoryRoot: null));
    }

    /// <summary>
    /// No deterministic root, no tree on this machine, and no root supplied: there is nothing to
    /// shorten against, and the absolute path is kept rather than dropped.
    /// </summary>
    [Fact]
    public void APathWithNoRootAnywhereIsKeptVerbatim()
    {
        const string path = "/elsewhere/agent/work/CartTests.cs";

        Assert.Equal(path, SourceLocationLookup.Relativize(path, repositoryRoot: null));
    }

    /// <summary>
    /// A malformed path is carried through rather than throwing.
    /// </summary>
    /// <remarks>
    /// On .NET, <see cref="Path.GetDirectoryName(string)"/> accepts this and returns a directory, so
    /// what is covered here is the ordinary route with odd input. The <c>ArgumentException</c> guard
    /// in the resolver is for the .NET Framework side of the netstandard2.0 target, where the same
    /// call rejects invalid path characters — unreachable from this test project, and kept because
    /// the assembly is built to run there too.
    /// </remarks>
    [Fact]
    public void AMalformedPathIsKeptRatherThanThrowing()
    {
        const string path = "\u0000invalid/CartTests.cs";

        Assert.Equal(path, SourceLocationLookup.Relativize(path, repositoryRoot: null));
    }

    /// <summary>
    /// A solution below the repository root no longer takes the root (Spec 022 §6): the path is
    /// repository-relative, as JUnit and TRX imports give it.
    /// </summary>
    [Fact]
    public void SourceFilesAreRelativeToTheGitRootUnderANestedSolution()
    {
        string repo = Directory.CreateTempSubdirectory("xping-relativize-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(repo, ".git"));
            string project = Directory.CreateDirectory(Path.Combine(repo, "src", "Shop")).FullName;
            File.WriteAllText(Path.Combine(repo, "src", "Shop.sln"), string.Empty);
            string file = Path.Combine(project, "CartTests.cs");
            File.WriteAllText(file, string.Empty);

            Assert.Equal("src/Shop/CartTests.cs", SourceLocationLookup.Relativize(file, repositoryRoot: null));
        }
        finally
        {
            Directory.Delete(repo, recursive: true);
        }
    }

    [Fact]
    public void APathThatMerelySharesAPrefixWithTheRootIsNotTruncated()
    {
        // "/build/shop-legacy" is not inside "/build/shop", and a naive prefix test would report it
        // as "-legacy/tests/CartTests.cs".
        Assert.Equal(
            "/build/shop-legacy/tests/CartTests.cs",
            SourceLocationLookup.Relativize("/build/shop-legacy/tests/CartTests.cs", "/build/shop"));
    }

    // ---------------------------------------------------------------------------
    // Probes
    //
    // Each returns the line of its own first statement, captured as it runs. Every one of them puts
    // that statement immediately below the opening brace, which is what lets the assertions accept
    // either line without accepting anything else — see AssertBodyStart.
    // ---------------------------------------------------------------------------

    private static int SyncProbe()
    {
        return Line();
    }

    private static async Task<int> AsyncProbe()
    {
        int line = Line();
        await Task.Yield();
        return line;
    }

    private static IEnumerable<int> IteratorProbe()
    {
        yield return Line();
    }

    private static int GenericProbe<T>()
    {
        return Line();
    }

    /// <summary>Declares a method the compiler emits no body, and so no sequence points, for.</summary>
    private abstract class Bodyless
    {
        public abstract int Declared();
    }

    private static class Nested
    {
        public static int Probe()
        {
            return Line();
        }
    }

    // ---------------------------------------------------------------------------
    // Helpers
    // ---------------------------------------------------------------------------

    /// <summary>
    /// Returns the line of the call — which, in every probe, is its first statement.
    /// </summary>
    private static int Line([System.Runtime.CompilerServices.CallerLineNumber] int line = 0) => line;

    /// <summary>
    /// Asserts a resolved line is the start of the body whose first statement is at
    /// <paramref name="firstStatement"/>.
    /// </summary>
    /// <remarks>
    /// Two lines are accepted because the compiler emits two different answers and both are correct.
    /// A debug build gives the method's opening brace its own sequence point, so that is what comes
    /// back; an optimised build has no reason to keep a point for a brace that generates no code, and
    /// the first thing with a sequence point is the first statement. Pinning either one alone passes
    /// under one configuration and fails under the other — which is exactly what CI caught. What
    /// holds under both is that the line is where the body starts, and the probes are written with
    /// their first statement directly below the brace so that span is these two lines and no more.
    /// </remarks>
    private static void AssertBodyStart(int? actual, int firstStatement)
    {
        Assert.NotNull(actual);
        Assert.InRange(actual.Value, firstStatement - 1, firstStatement);
    }

    private static (string? File, int? Line) Of(string name) =>
        SourceLocationLookup.Of(typeof(SourceLocationLookupTests).GetMethod(name, Probes)!);
}
