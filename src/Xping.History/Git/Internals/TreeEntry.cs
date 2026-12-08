// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.History.Git.Internals;

/// <summary>One line of <c>git ls-tree -z</c>, or one entry fed to <c>git mktree -z</c>.</summary>
internal sealed record TreeEntry(string Mode, string Type, string Id, string Name)
{
    public const string FileMode = "100644";

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    public bool IsTree => Type == "tree";

    public bool IsRegularFile => Type == "blob" && Mode is FileMode or "100755";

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

            entries.Add(new TreeEntry(head[0], head[1], head[2], Utf8.GetString(record[(tab + 1)..])));
        }

        return entries;
    }

    /// <summary>The entries as <c>git mktree -z</c> input.</summary>
    public static byte[] Format(IEnumerable<TreeEntry> entries)
    {
        StringBuilder text = new();
        foreach (TreeEntry entry in entries)
            text.Append(entry.Mode).Append(' ').Append(entry.Type).Append(' ').Append(entry.Id).Append('\t').Append(entry.Name).Append('\0');
        return Utf8.GetBytes(text.ToString());
    }
}
