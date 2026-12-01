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

    /// <summary>The compaction state.</summary>
    public const string State = "stats/state.json";

    /// <summary>The folder of stats shards.</summary>
    public const string Shards = "stats/tests/";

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
}
