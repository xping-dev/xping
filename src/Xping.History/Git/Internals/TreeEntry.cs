// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.History.Git.Internals;

/// <summary>One line of <c>git ls-tree -z</c>, or one entry fed to <c>git mktree -z</c>.</summary>
/// <remarks>
/// <see cref="Key"/> holds the name's raw bytes, one char per byte (Latin-1), so a name that isn't
/// valid UTF-8 survives a rebuild unchanged and two such names never collapse into one (§6.6).
/// </remarks>
internal sealed record TreeEntry(string Mode, string Type, string Id, string Key)
{
    public const string FileMode = "100644";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>The name decoded as UTF-8; lossy for names that aren't valid UTF-8.</summary>
    public string Name => Utf8.GetString(Encoding.Latin1.GetBytes(Key));

    public bool IsTree => Type == "tree";

    public bool IsRegularFile => Type == "blob" && Mode is FileMode or "100755";

    /// <summary>The <see cref="Key"/> of a name the store writes.</summary>
    public static string KeyOf(string name) => Encoding.Latin1.GetString(Utf8.GetBytes(name));

    /// <summary>An entry the store writes, named by its UTF-8 name.</summary>
    public static TreeEntry Named(string mode, string type, string id, string name) => new(mode, type, id, KeyOf(name));

    /// <summary>Parses <c>&lt;mode&gt; SP &lt;type&gt; SP &lt;id&gt; TAB &lt;name&gt; NUL</c> records.</summary>
    public static List<TreeEntry> Parse(ReadOnlySpan<byte> output)
    {
        List<TreeEntry> entries = [];
        while (!output.IsEmpty)
        {
            int end = output.IndexOf((byte)0);
            ReadOnlySpan<byte> record = end < 0 ? output : output[..end];
            output = end < 0 ? [] : output[(end + 1)..];

            int tab = record.IndexOf((byte)'\t');
            if (tab < 0)
                continue;

            string[] head = Utf8.GetString(record[..tab]).Split(' ');
            if (head.Length != 3)
                continue;

            entries.Add(new TreeEntry(head[0], head[1], head[2], Encoding.Latin1.GetString(record[(tab + 1)..])));
        }

        return entries;
    }

    /// <summary>The entries as <c>git mktree -z</c> input, names byte for byte as listed.</summary>
    public static byte[] Format(IEnumerable<TreeEntry> entries)
    {
        StringBuilder text = new();
        foreach (TreeEntry entry in entries)
            text.Append(entry.Mode).Append(' ').Append(entry.Type).Append(' ').Append(entry.Id).Append('\t').Append(entry.Key).Append('\0');
        return Encoding.Latin1.GetBytes(text.ToString());
    }
}
