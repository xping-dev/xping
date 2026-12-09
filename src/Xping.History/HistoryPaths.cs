// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security.Cryptography;
using System.Text;
using Xping.Session.Identity;

namespace Xping.History;

/// <summary>The files on the history branch (Spec 006 §3). Nothing else on the branch is read.</summary>
public static class HistoryPaths
{
    /// <summary>Marks the branch as Xping history.</summary>
    public const string Meta = "meta.json";

    /// <summary>The folder of run files, one per job.</summary>
    public const string Runs = "runs/";

    /// <summary>The folder of change files (Spec 083 §5).</summary>
    public const string Changes = "changes/";

    /// <summary>The folder of the compaction state, the shards and the fold markers.</summary>
    public const string Stats = "stats/";

    /// <summary>The compaction state.</summary>
    public const string State = "stats/state.json";

    /// <summary>The folder of stats shards.</summary>
    public const string Shards = "stats/tests/";

    /// <summary>
    /// The folder of fold markers: one empty file per run file in <c>state.folded</c>, named as the run
    /// file (Spec 006 §6.4), so a reader finds the pending runs in the tree listing alone.
    /// </summary>
    public const string Folded = "stats/folded/";

    /// <summary>The fold marker of a run file: <c>stats/folded/&lt;name&gt;.json</c> for <c>runs/&lt;name&gt;.json</c>.</summary>
    /// <param name="runPath">A path under <see cref="Runs"/>.</param>
    /// <returns>The marker's path.</returns>
    /// <exception cref="ArgumentException">The path is not under <see cref="Runs"/>.</exception>
    public static string FoldMarker(string runPath)
    {
        ArgumentNullException.ThrowIfNull(runPath);
        if (!runPath.StartsWith(Runs, StringComparison.Ordinal))
            throw new ArgumentException($"'{runPath}' is not under {Runs}.", nameof(runPath));

        return Folded + runPath[Runs.Length..];
    }

    /// <summary>
    /// The change file of a commit: <c>changes/&lt;xx&gt;/&lt;commitSha&gt;.json</c>, where <c>xx</c> is
    /// the SHA's first two characters (Spec 083 §5.1), so an append rewrites one small subtree.
    /// </summary>
    /// <param name="commitSha">The commit's SHA, lowercase hex.</param>
    /// <returns>The file's path.</returns>
    /// <exception cref="ArgumentException">The SHA is shorter than two characters.</exception>
    public static string Change(string commitSha)
    {
        ArgumentNullException.ThrowIfNull(commitSha);
        if (commitSha.Length < 2)
            throw new ArgumentException($"'{commitSha}' is not a commit SHA.", nameof(commitSha));

        return $"{Changes}{commitSha[..2]}/{commitSha}.json";
    }

    /// <summary>
    /// The shard that holds a test key's entries: <c>stats/tests/&lt;xx&gt;.json</c>, where <c>xx</c>
    /// is the first two lowercase hex characters of SHA-256 over the UTF-8 declaration key (Spec 006
    /// §6.2). Every case, concrete class, environment and target of one declaration share it.
    /// </summary>
    /// <param name="testKey">An identity key, or a declaration key.</param>
    /// <returns>The shard's path.</returns>
    public static string Shard(string testKey)
    {
        ArgumentNullException.ThrowIfNull(testKey);

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(IdentityKeys.DeclarationKey(testKey)));
        return Shards + Convert.ToHexStringLower(hash, 0, 1) + ".json";
    }

    /// <summary>
    /// Whether a path is a history path (Spec 084 §2): <see cref="Meta"/>, or under <see cref="Runs"/>,
    /// <see cref="Changes"/> or <see cref="Stats"/>. Other files on the branch are ignored.
    /// </summary>
    /// <param name="path">A path on the branch.</param>
    /// <returns>Whether it is one.</returns>
    public static bool IsHistoryPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path == Meta
            || path.StartsWith(Runs, StringComparison.Ordinal)
            || path.StartsWith(Changes, StringComparison.Ordinal)
            || path.StartsWith(Stats, StringComparison.Ordinal);
    }
}
