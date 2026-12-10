// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Xping.Session.Identity;

namespace Xping.Session.Diagnostics;

/// <summary>
/// Finds the file and line a test method is declared at, by reading the assembly's Portable PDB.
/// </summary>
/// <remarks>
/// <para>
/// Shared by all three adapters because none of the frameworks answers this. xUnit exposes
/// <c>ITestCase.SourceInformation</c>, but only when the runner opted into source discovery; NUnit's
/// <c>ITest</c> and MSTest's <c>TestContext</c> expose nothing at all. What all three do have is a
/// real <see cref="MethodInfo"/> for the test, and a method's metadata token is enough to find its
/// sequence points — the same route VSTest's <c>DiaSession</c> takes to populate Test Explorer.
/// </para>
/// <para>
/// The line reported is where the method body starts, not the <c>[Test]</c> attribute and not the
/// signature. A PDB records where code is, and an attribute is not code; the first sequence point of
/// a method body is the nearest true thing available. This matches what <c>DiaSession</c> returns, so
/// a test navigated to from a report lands where the IDE would have put it.
/// </para>
/// <para>
/// Which line that is depends on how the assembly was built. A debug build gives the opening brace
/// its own sequence point and that is what comes back; an optimised build keeps no point for a brace
/// that generates no code, so the first executable statement is the first thing the PDB can name —
/// which may be several lines down when the body opens with comments. Both sit inside the method, so
/// nothing downstream needs to know which it got, but a test pinning one exact line will pass under
/// one configuration and fail under the other.
/// </para>
/// <para>
/// The path is a stored value (<c>identity.source.file</c>), so it follows the importers' rule,
/// <see cref="SourcePaths.RepoRelative"/>, against a root the caller passes (Spec 061 §3): the SDK
/// passes <see cref="RepositoryRoot.Find"/> of the test binary's folder. A path the rule can't place
/// gives no location rather than an absolute path from another machine.
/// </para>
/// <para>
/// Every failure is silent. A missing PDB, a <c>DebugType=none</c> build, a single-file host with no
/// assembly location, a dynamic method with no token — each yields two nulls, and the report simply
/// omits the location. Source location is a convenience laid over a test run and must never be able
/// to disturb one.
/// </para>
/// </remarks>
public static class SourceLocationLookup
{
    // The root a deterministic build rewrites source paths to when ContinuousIntegrationBuild is set
    // and no SourceRoot maps the path. What follows it is already repository-relative.
    private const string DeterministicRoot = "/_/";

    // Per-method PDB paths and lines, as the PDB spells them. A [TestCase]/[Theory]/[DataRow] method
    // arrives once per case, and the blob walk below should happen once per method rather than once
    // per execution. The root is applied per call, so one cache serves every caller's root.
    private static readonly ConcurrentDictionary<MethodInfo, (string?, int?)> _locations = new();

    // Per-assembly readers. Held for the process lifetime deliberately: the MetadataReader borrows
    // memory owned by its provider, so disposing the provider would invalidate every reader handed
    // out from it. One mapped PDB per test assembly is a bounded cost.
    //
    // Lazy rather than a bare value, because GetOrAdd may run its factory on several threads at once
    // and keep only one result. For the per-method cache above that costs a repeated computation;
    // here it would open the PDB more than once and drop the losing handle without disposing it,
    // which under a parallelised suite is a file handle leak rather than a wasted cycle.
    private static readonly ConcurrentDictionary<Assembly, Lazy<AssemblyDebugInfo?>> _assemblies = new();

    /// <summary>
    /// Returns the source file and line the given method is declared at.
    /// </summary>
    /// <param name="method">The test method, or <see langword="null"/>.</param>
    /// <param name="repositoryRoot">
    /// The repository root the file is made relative to: <see cref="RepositoryRoot.Find"/> of the
    /// test binary's folder.
    /// </param>
    /// <returns>
    /// The repository-relative file, with <c>/</c> separators, and its line; or two nulls when no
    /// debug information could be read or the file is not under <paramref name="repositoryRoot"/>.
    /// </returns>
    /// <remarks>
    /// A deterministic build's path (<c>/_/…</c>) is already repository-relative and is kept without
    /// the prefix, unless it has a <c>..</c> segment. A path under another deterministic root
    /// (<c>/_1/</c>, <c>/_2/</c>…, a SourceLink root such as a submodule) gives no location: the PDB
    /// doesn't say where that root sits in the repository. Any other path goes through
    /// <see cref="SourcePaths.RepoRelative"/>.
    /// </remarks>
    public static (string? File, int? Line) Of(MethodInfo? method, string? repositoryRoot)
    {
        if (method == null)
            return (null, null);

        (string? path, int? line) = PdbLocationOf(method);
        return ToSourceFile(path, repositoryRoot) is { } file ? (file, line) : (null, null);
    }

    /// <summary>The path and line as the PDB records them, before any root is applied.</summary>
    /// <param name="method">The method.</param>
    /// <returns>The PDB's path and line, or two nulls.</returns>
    internal static (string? Path, int? Line) PdbLocationOf(MethodInfo method) => _locations.GetOrAdd(method, Resolve);

    /// <summary>
    /// Turns the path a PDB records into a stored <c>source.file</c>, or <see langword="null"/>.
    /// </summary>
    /// <param name="path">The path as the PDB spells it.</param>
    /// <param name="repositoryRoot">The caller's repository root.</param>
    /// <returns>The repository-relative path, or <see langword="null"/>.</returns>
    internal static string? ToSourceFile(string? path, string? repositoryRoot)
    {
        if (string.IsNullOrEmpty(path))
            return null;

        string normalized = path!.Replace('\\', '/');

        if (normalized.StartsWith(DeterministicRoot, StringComparison.Ordinal))
        {
            string relative = normalized.Substring(DeterministicRoot.Length);
            return relative.Length == 0 || relative.Split('/').Contains("..") ? null : relative;
        }

        if (IsOtherDeterministicRoot(normalized))
            return null;

        return SourcePaths.RepoRelative(path, repositoryRoot);
    }

    // "/_1/", "/_2/"…: the extra roots SourceLink maps, whose place in the repository the PDB doesn't
    // record.
    private static bool IsOtherDeterministicRoot(string path)
    {
        if (!path.StartsWith("/_", StringComparison.Ordinal))
            return false;

        int i = 2;
        while (i < path.Length && path[i] >= '0' && path[i] <= '9')
            i++;

        return i > 2 && i < path.Length && path[i] == '/';
    }

    [SuppressMessage("Design", "CA1031", Justification = "Best-effort PDB read: no failure of reflection or symbol reading is worth failing a test run over.")]
    private static (string?, int?) Resolve(MethodInfo method)
    {
        try
        {
            // An async or iterator test has its body moved into a state machine; the method the
            // author wrote keeps only hidden sequence points. Following the redirect matters more
            // than it sounds — the tests most likely to be flaky are the ones most likely to be
            // async, and they are exactly the ones this would otherwise lose.
            MethodInfo target = StateMachineBodyOf(method) ?? method;

            AssemblyDebugInfo? debug = DebugInfoOf(target.Module.Assembly);
            if (debug == null)
                return (null, null);

            return SequencePointOf(debug, target.MetadataToken);
        }
        catch (Exception)
        {
            // Reflection over a method whose declaring assembly cannot be fully loaded, a token a
            // dynamic method does not have, a PDB that does not match the assembly: none of them is
            // worth failing a test run over.
            return (null, null);
        }
    }

    /// <summary>
    /// Returns the <c>MoveNext</c> the compiler moved a method's body into, when it moved one.
    /// </summary>
    private static MethodInfo? StateMachineBodyOf(MethodInfo method)
    {
        Type? stateMachine = method.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType
            ?? method.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType;

        return stateMachine?.GetMethod(
            "MoveNext",
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
    }

    /// <summary>
    /// Reads the first visible sequence point of a method: the PDB's path and the line.
    /// </summary>
    private static (string?, int?) SequencePointOf(AssemblyDebugInfo debug, int metadataToken)
    {
        MethodDefinitionHandle definition = MetadataTokens.MethodDefinitionHandle(metadataToken);
        MethodDebugInformation information = debug.Reader.GetMethodDebugInformation(
            definition.ToDebugInformationHandle());

        if (information.SequencePointsBlob.IsNil)
            return (null, null);

        DocumentHandle document = default;
        int line = 0;
        bool found = false;

        foreach (SequencePoint point in information.GetSequencePoints())
        {
            // A hidden point marks compiler-generated code and carries the sentinel line 0xFEEFEE.
            // Taking one would report a line no reader could find in the file.
            if (point.IsHidden)
                continue;

            // The lowest line rather than the first point in IL order: a state machine's MoveNext
            // begins at the resume dispatch, which the compiler maps back to a point inside the
            // body rather than at its start.
            if (!found || point.StartLine < line)
            {
                document = point.Document;
                line = point.StartLine;
                found = true;
            }
        }

        if (!found || document.IsNil)
            return (null, null);

        return (debug.Reader.GetString(debug.Reader.GetDocument(document).Name), line);
    }

    private static AssemblyDebugInfo? DebugInfoOf(Assembly assembly) =>
        _assemblies.GetOrAdd(
            assembly,
            static key => new Lazy<AssemblyDebugInfo?>(
                () => OpenDebugInfo(key), LazyThreadSafetyMode.ExecutionAndPublication)).Value;

    private static AssemblyDebugInfo? OpenDebugInfo(Assembly assembly)
    {
        try
        {
            string location = assembly.Location;

            // Single-file hosts and assemblies loaded from memory report no location, and there is
            // no file to look beside.
            if (string.IsNullOrEmpty(location) || !File.Exists(location))
                return null;

            var peReader = new PEReader(File.OpenRead(location));

            // Covers both shapes in one call: a .pdb sitting beside the assembly, and one embedded
            // into the assembly by DebugType=embedded. It also honours the path recorded in the
            // debug directory, so an out-of-tree symbol file is found where a guess would miss it.
            if (!peReader.TryOpenAssociatedPortablePdb(location, File.OpenRead, out MetadataReaderProvider? provider, out _)
                || provider == null)
            {
                peReader.Dispose();
                return null;
            }

            return new AssemblyDebugInfo(peReader, provider, provider.GetMetadataReader());
        }
        catch (Exception ex) when (
            ex is IOException
                or UnauthorizedAccessException
                or BadImageFormatException
                or NotSupportedException
                or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// A test assembly's debug metadata.
    /// </summary>
    private sealed class AssemblyDebugInfo
    {
        // Neither is read after construction. They are held so that the memory the MetadataReader
        // borrows stays owned for as long as the reader is reachable: an embedded PDB is read
        // through a block the PEReader owns, and finalizing either one would leave the reader
        // pointing at freed memory.
        private readonly PEReader _peReader;
        private readonly MetadataReaderProvider _provider;

        public AssemblyDebugInfo(PEReader peReader, MetadataReaderProvider provider, MetadataReader reader)
        {
            _peReader = peReader;
            _provider = provider;
            Reader = reader;
        }

        /// <summary>Gets the reader over the assembly's Portable PDB.</summary>
        public MetadataReader Reader { get; }
    }
}
