// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace Xping.Providers.Backfill;

/// <summary>
/// Extracts a provider's result archive into a job's directory (Spec 052 §7.3). The archive is
/// untrusted: sizes are counted as bytes are written, never taken from headers, and every name
/// must stay under the directory.
/// </summary>
public static class BackfillArchive
{
    /// <summary>The most read from the archive stream: 256 MiB.</summary>
    public const long MaxReadBytes = 256L * 1024 * 1024;

    /// <summary>The most zip entries or gzip members: 10 000.</summary>
    public const int MaxEntries = 10_000;

    /// <summary>The most written in total: 1 GiB.</summary>
    public const long MaxExtractedBytes = 1024L * 1024 * 1024;

    /// <summary>The most one gzip member may inflate to: 256 MiB.</summary>
    public const long MaxMemberBytes = 256L * 1024 * 1024;

    private const int BufferSize = 80 * 1024;
    private const int UnixFileType = 0xF000;
    private const int UnixRegularFile = 0x8000;
    private const int UnixDirectory = 0x4000;

    /// <summary>Extracts a zip archive.</summary>
    /// <param name="zip">The archive; read to its end, not disposed.</param>
    /// <param name="directory">The job's directory, owned by the caller; created when missing.</param>
    /// <param name="ct">Cancels the extraction; the directory is emptied.</param>
    /// <returns>What was extracted, or why the archive was refused (the directory is then emptied).</returns>
    public static Task<ArchiveExtraction> ExtractAsync(Stream zip, string directory, CancellationToken ct) =>
        ExtractAsync(zip, directory, ArchiveLimits.Default, ct);

    /// <summary>
    /// Extracts a gzip stream of one or more members, each to <c>&lt;directory&gt;/&lt;prefix&gt;-&lt;n&gt;.xml</c>
    /// from 1 (Spec 054 §6.1). Member names are ignored; each member's CRC-32 and length are checked.
    /// </summary>
    /// <param name="gzip">The stream; read to its end, not disposed.</param>
    /// <param name="directory">The job's directory, owned by the caller; created when missing.</param>
    /// <param name="prefix">The file name prefix: a plain file name.</param>
    /// <param name="ct">Cancels the extraction; the directory is emptied.</param>
    /// <returns>What was extracted, or why the stream was refused (the directory is then emptied).</returns>
    public static Task<ArchiveExtraction> ExtractGzipAsync(Stream gzip, string directory, string prefix, CancellationToken ct) =>
        ExtractGzipAsync(gzip, directory, prefix, ArchiveLimits.Default, ct);

    internal static async Task<ArchiveExtraction> ExtractAsync(Stream zip, string directory, ArchiveLimits limits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(zip);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(limits);
        string root = Root(directory);
        return await EmptiedUnlessExtractedAsync(root, () => ExtractZipAsync(zip, root, limits, ct)).ConfigureAwait(false);
    }

    internal static async Task<ArchiveExtraction> ExtractGzipAsync(
        Stream gzip, string directory, string prefix, ArchiveLimits limits, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(gzip);
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentException.ThrowIfNullOrEmpty(prefix);
        ArgumentNullException.ThrowIfNull(limits);
        if (prefix is "." or ".." || prefix.IndexOfAny(['/', '\\', ':']) >= 0 || prefix.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new ArgumentException($"'{prefix}' is not a plain file name.", nameof(prefix));
        string root = Root(directory);
        return await EmptiedUnlessExtractedAsync(root, () => ExtractMembersAsync(gzip, root, prefix, limits, ct)).ConfigureAwait(false);
    }

    private static async Task<ArchiveExtraction> EmptiedUnlessExtractedAsync(string root, Func<Task<ArchiveExtraction>> extract)
    {
        try
        {
            ArchiveExtraction result = await extract().ConfigureAwait(false);
            if (!result.Extracted)
                Empty(root);
            return result;
        }
        catch
        {
            // Cancelled or a disk failure: nothing half-written is left for the caller to import.
            Empty(root);
            throw;
        }
    }

    private static async Task<ArchiveExtraction> ExtractZipAsync(Stream zip, string root, ArchiveLimits limits, CancellationToken ct)
    {
        // ZipArchive needs a seekable stream; a temp file outside the job's directory, not memory,
        // holds up to the read limit.
        string tempPath = Path.Combine(Path.GetTempPath(), "xping-backfill-" + Guid.NewGuid().ToString("N") + ".zip");
        FileStream copy = new(
            tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, BufferSize, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
        await using (copy.ConfigureAwait(false))
        {
            var input = new LimitedReadStream(zip, limits.ReadBytes);
            await using (input.ConfigureAwait(false))
            {
                try
                {
                    await input.CopyToAsync(copy, BufferSize, ct).ConfigureAwait(false);
                }
                catch (IOException) when (input.LimitExceeded)
                {
                    return Refused(ArchiveRefusal.Limit, $"the archive is over {Size(limits.ReadBytes)}");
                }
            }

            if (await CountEntriesAsync(copy, limits.Entries, ct).ConfigureAwait(false) > limits.Entries)
                return Refused(ArchiveRefusal.Limit, $"the archive has more than {limits.Entries} entries");

            copy.Position = 0;
            ZipArchive archive;
            try
            {
                archive = await ZipArchive.CreateAsync(copy, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, ct)
                    .ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                return Refused(ArchiveRefusal.Corrupt, "the stream is not a zip archive");
            }

            await using (archive.ConfigureAwait(false))
                return await ExtractEntriesAsync(archive, root, limits, ct).ConfigureAwait(false);
        }
    }

    private static async Task<ArchiveExtraction> ExtractEntriesAsync(ZipArchive archive, string root, ArchiveLimits limits, CancellationToken ct)
    {
        System.Collections.ObjectModel.ReadOnlyCollection<ZipArchiveEntry> entries;
        try
        {
            entries = archive.Entries;
        }
        catch (InvalidDataException)
        {
            return Refused(ArchiveRefusal.Corrupt, "the zip's central directory is damaged");
        }

        if (entries.Count > limits.Entries)
            return Refused(ArchiveRefusal.Limit, $"the archive has more than {limits.Entries} entries");

        // Case-insensitive and NFC-normalized: on macOS and Windows two names differing in case are
        // one file, and APFS also takes a name's NFC and NFD forms for one.
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var filesByName = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<(ZipArchiveEntry Entry, string Path)>();
        var directories = new List<string>();
        var nested = new List<string[]>();
        foreach (ZipArchiveEntry entry in entries)
        {
            string raw = entry.FullName;
            bool isDirectory = raw.Length > 0 && raw[^1] is '/' or '\\';
            string name = isDirectory ? raw[..^1] : raw;
            if (CheckName(name) is { } problem)
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{Printable(raw)}' {problem}");

            int type = (int)((uint)entry.ExternalAttributes >> 16) & UnixFileType;
            if (type != 0 && type != (isDirectory ? UnixDirectory : UnixRegularFile))
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{Printable(raw)}' is not a regular file");

            string[] segments = name.Split('/', '\\');
            string relative = string.Join('/', segments).Normalize(NormalizationForm.FormC);
            if (!names.Add(relative))
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{Printable(raw)}' appears twice");

            string path = Path.GetFullPath(Path.Combine([root, .. segments]));
            if (!path.StartsWith(root, StringComparison.Ordinal))
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{Printable(raw)}' resolves outside the directory");

            nested.Add(segments);
            if (isDirectory)
            {
                directories.Add(path);
            }
            else
            {
                filesByName.Add(relative);
                files.Add((entry, path));
            }
        }

        // A file named like another entry's parent can't be written; refused before anything is.
        foreach (string[] segments in nested)
        {
            for (int i = 1; i < segments.Length; i++)
            {
                string parent = string.Join('/', segments[..i]).Normalize(NormalizationForm.FormC);
                if (filesByName.Contains(parent))
                    return Refused(ArchiveRefusal.Corrupt, $"the entry '{Printable(string.Join('/', segments))}' is inside the file '{Printable(parent)}'");
            }
        }

        if (files.Count == 0)
            return Refused(ArchiveRefusal.Corrupt, "the archive has no files");

        foreach (string directory in directories)
        {
            if (!TryCreateDirectory(directory, root))
                return Refused(ArchiveRefusal.Corrupt, $"the directory '{Printable(directory[root.Length..])}' can't be created beside another entry");
        }

        byte[] buffer = new byte[BufferSize];
        long total = 0;
        foreach ((ZipArchiveEntry entry, string path) in files)
        {
            string printable = Printable(entry.FullName);
            var crc = new Crc32();
            long written = 0;
            FileStream output;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
#pragma warning disable CA2000 // Disposed by the await using right after the catch; the analyzer loses it across the catch.
                output = Create(path);
#pragma warning restore CA2000
            }
            catch (IOException) when (Clashes(path, root))
            {
                // A name the filesystem takes for one already written, by a folding the name checks
                // don't know: the archive's fault, not the disk's. Any other failure is the disk's,
                // and is rethrown (§7.3).
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{printable}' can't be written beside another entry");
            }

            try
            {
                await using (output.ConfigureAwait(false))
                {
                    Stream input = await entry.OpenAsync(ct).ConfigureAwait(false);
                    await using (input.ConfigureAwait(false))
                    {
                        int read;
                        while ((read = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                        {
                            written += read;
                            total += read;
                            if (total > limits.ExtractedBytes)
                                return Refused(ArchiveRefusal.Limit, $"the archive extracts to more than {Size(limits.ExtractedBytes)}");
                            crc.Append(buffer.AsSpan(0, read));
                            await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is InvalidDataException or NotSupportedException)
            {
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{printable}' is damaged or uses an unsupported format");
            }

            if (written != entry.Length)
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{printable}' doesn't have the size its header gives");
            if (crc.Value != entry.Crc32)
                return Refused(ArchiveRefusal.Corrupt, $"the entry '{printable}' fails its CRC-32");
        }

        return new ArchiveExtraction(true, files.Count, total, null, null);
    }

    private static async Task<ArchiveExtraction> ExtractMembersAsync(
        Stream gzip, string root, string prefix, ArchiveLimits limits, CancellationToken ct)
    {
        Directory.CreateDirectory(root);
        var input = new LimitedReadStream(gzip, limits.ReadBytes);
        await using (input.ConfigureAwait(false))
        {
            byte[] buffer = new byte[BufferSize];
            byte[] trailer = new byte[8];
            int members = 0;
            long total = 0;
            try
            {
                int first;
                while ((first = await input.ReadByteAsync(ct).ConfigureAwait(false)) >= 0)
                {
                    members++;
                    if (members > limits.Entries)
                        return Refused(ArchiveRefusal.Limit, $"the stream has more than {limits.Entries} members");
                    if (await SkipHeaderAsync(input, first, ct).ConfigureAwait(false) is { } problem)
                        return Refused(ArchiveRefusal.Corrupt, $"gzip member {members} {problem}");

                    string path = Path.Combine(root, string.Create(CultureInfo.InvariantCulture, $"{prefix}-{members}.xml"));
                    var crc = new Crc32();
                    long written = 0;
                    FileStream output;
                    try
                    {
#pragma warning disable CA2000 // Disposed by the await using right after the catch; the analyzer loses it across the catch.
                        output = Create(path);
#pragma warning restore CA2000
                    }
                    catch (IOException) when (!input.LimitExceeded && Clashes(path, root))
                    {
                        return Refused(ArchiveRefusal.Corrupt, $"gzip member {members} can't be written: the directory already holds its file");
                    }

                    await using (output.ConfigureAwait(false))
                    {
                        input.OneByteAtATime = true;
                        var inflate = new DeflateStream(input, CompressionMode.Decompress, leaveOpen: true);
                        await using (inflate.ConfigureAwait(false))
                        {
                            int read;
                            while ((read = await inflate.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                            {
                                written += read;
                                total += read;
                                if (written > limits.MemberBytes)
                                    return Refused(ArchiveRefusal.Limit, $"gzip member {members} inflates to more than {Size(limits.MemberBytes)}");
                                if (total > limits.ExtractedBytes)
                                    return Refused(ArchiveRefusal.Limit, $"the stream inflates to more than {Size(limits.ExtractedBytes)}");
                                crc.Append(buffer.AsSpan(0, read));
                                await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                            }
                        }
                    }

                    input.OneByteAtATime = false;
                    if (await input.ReadAtLeastAsync(trailer, trailer.Length, throwOnEndOfStream: false, ct).ConfigureAwait(false) < trailer.Length)
                        return Refused(ArchiveRefusal.Corrupt, $"gzip member {members} is truncated");
                    if (BinaryPrimitives.ReadUInt32LittleEndian(trailer) != crc.Value)
                        return Refused(ArchiveRefusal.Corrupt, $"gzip member {members} fails its CRC-32");
                    if (BinaryPrimitives.ReadUInt32LittleEndian(trailer.AsSpan(4)) != unchecked((uint)written))
                        return Refused(ArchiveRefusal.Corrupt, $"gzip member {members} doesn't have the length its trailer gives");
                }
            }
            catch (IOException) when (input.LimitExceeded)
            {
                return Refused(ArchiveRefusal.Limit, $"the stream is over {Size(limits.ReadBytes)}");
            }
            catch (InvalidDataException)
            {
                return Refused(ArchiveRefusal.Corrupt, $"gzip member {members} is damaged");
            }

            return members == 0
                ? Refused(ArchiveRefusal.Corrupt, "the stream is empty")
                : new ArchiveExtraction(true, members, total, null, null);
        }
    }

    // RFC 1952 §2.3. Returns the problem, or null with the stream at the member's deflate data.
    private static async Task<string?> SkipHeaderAsync(LimitedReadStream input, int first, CancellationToken ct)
    {
        const int FlagHeaderCrc = 0x02, FlagExtra = 0x04, FlagName = 0x08, FlagComment = 0x10, FlagReserved = 0xE0;
        byte[] header = new byte[10];
        header[0] = (byte)first;
        if (await input.ReadAtLeastAsync(header.AsMemory(1), 9, throwOnEndOfStream: false, ct).ConfigureAwait(false) < 9)
            return "is truncated";
        if (header[0] != 0x1F || header[1] != 0x8B)
            return "is not gzip";
        if (header[2] != 8)
            return "uses a compression method other than deflate";

        int flags = header[3];
        if ((flags & FlagReserved) != 0)
            return "sets reserved flags";
        if ((flags & FlagExtra) != 0)
        {
            if (await input.ReadAtLeastAsync(header.AsMemory(0, 2), 2, throwOnEndOfStream: false, ct).ConfigureAwait(false) < 2)
                return "is truncated";
            int extra = BinaryPrimitives.ReadUInt16LittleEndian(header);
            for (int i = 0; i < extra; i++)
            {
                if (await input.ReadByteAsync(ct).ConfigureAwait(false) < 0)
                    return "is truncated";
            }
        }

        // The name is ignored (Spec 054 §6.1): files are numbered, never named by the archive.
        foreach (int flag in (int[])[FlagName, FlagComment])
        {
            if ((flags & flag) == 0)
                continue;
            int b;
            while ((b = await input.ReadByteAsync(ct).ConfigureAwait(false)) > 0)
            {
            }

            if (b < 0)
                return "is truncated";
        }

        if ((flags & FlagHeaderCrc) != 0
            && await input.ReadAtLeastAsync(header.AsMemory(0, 2), 2, throwOnEndOfStream: false, ct).ConfigureAwait(false) < 2)
        {
            return "is truncated";
        }

        return null;
    }

    // The problem with an entry name (without a directory entry's trailing separator), or null.
    private static string? CheckName(string name)
    {
        if (name.Length == 0)
            return "has an empty name";
        foreach (char c in name)
        {
            if (c < ' ')
                return "has a control character in its name";
        }

        if (name[0] is '/' or '\\')
            return "is rooted";
        if (name.Length >= 2 && char.IsAsciiLetter(name[0]) && name[1] == ':')
            return "has a drive letter";

        // On Windows ':' names an alternate data stream and a trailing dot or space is dropped, so
        // 'a.xml:x' and 'a.xml.' are 'a.xml'; refused everywhere, so every OS reads an archive alike.
        if (name.Contains(':', StringComparison.Ordinal))
            return "has a ':' in its name";
        foreach (string segment in name.Split('/', '\\'))
        {
            if (segment is "" or "." or "..")
                return "has an empty, '.' or '..' segment";
            if (segment[^1] is '.' or ' ')
                return "has a segment ending in a dot or a space";
        }

        // A lone surrogate has no normal form, so the duplicate check couldn't compare the name.
        try
        {
            _ = name.Normalize(NormalizationForm.FormC);
        }
        catch (ArgumentException)
        {
            return "has an invalid character in its name";
        }

        return null;
    }

    private static FileStream Create(string path) =>
        new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous);

    private static bool TryCreateDirectory(string path, string root)
    {
        try
        {
            Directory.CreateDirectory(path);
            return true;
        }
        catch (IOException) when (Clashes(path, root))
        {
            return false;
        }
    }

    // A failed create is the archive's fault only when something is already in the way: the path, or
    // a file where one of its folders under root should be. A read-only or full disk is not that.
    private static bool Clashes(string path, string root)
    {
        if (File.Exists(path) || Directory.Exists(path))
            return true;
        for (string? parent = Path.GetDirectoryName(path); parent is not null && parent.Length >= root.Length; parent = Path.GetDirectoryName(parent))
        {
            if (File.Exists(parent))
                return true;
        }

        return false;
    }

    // Counts the entries the zip reader would load, stopping past the limit: the reader makes an object
    // per entry before anything can count them. The reader takes the zip64 record only when an EOCD
    // field is saturated, so a zip64 record can disagree with what it walks: both records' counts are
    // taken, and the headers are walked from both records' central-directory offsets; the largest
    // wins. A saturated EOCD field is zip64's sentinel and is left out. 0 when there is no record;
    // the reader then finds the archive corrupt.
    internal static async Task<long> CountEntriesAsync(FileStream file, int limit, CancellationToken ct)
    {
        const int EndRecord = 22, Locator = 20, Zip64Record = 56, Header = 46;
        long length = file.Length;
        if (length < EndRecord)
            return 0;
        byte[] tail = new byte[(int)Math.Min(length, EndRecord + ushort.MaxValue)];
        long tailAt = length - tail.Length;
        file.Position = tailAt;
        await file.ReadExactlyAsync(tail, ct).ConfigureAwait(false);

        // The reader takes the record nearest the end, so this does too.
        int end = tail.Length - EndRecord;
        while (end >= 0 && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end)) != 0x06054B50)
            end--;
        if (end < 0)
            return 0;
        ushort endCount = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(end + 10));
        uint endStart = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(end + 16));
        long declared = endCount;
        List<ulong> starts = [endStart];

        long endAt = tailAt + end;
        byte[] block = new byte[Zip64Record];
        if (endAt >= Locator)
        {
            file.Position = endAt - Locator;
            await file.ReadExactlyAsync(block.AsMemory(0, Locator), ct).ConfigureAwait(false);
            ulong zip64At = BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(8));
            if (BinaryPrimitives.ReadUInt32LittleEndian(block) == 0x07064B50 && length >= Zip64Record && zip64At <= (ulong)(length - Zip64Record))
            {
                file.Position = (long)zip64At;
                await file.ReadExactlyAsync(block, ct).ConfigureAwait(false);
                if (BinaryPrimitives.ReadUInt32LittleEndian(block) == 0x06064B50)
                {
                    // A saturated EOCD field is zip64's sentinel, not a value: the reader takes zip64's.
                    long zip64Count = (long)Math.Min(BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(32)), long.MaxValue);
                    declared = endCount == ushort.MaxValue ? zip64Count : Math.Max(declared, zip64Count);
                    if (endStart == uint.MaxValue)
                        starts.Clear();
                    starts.Add(BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(48)));
                }
            }
        }

        if (declared > limit)
            return declared;

        // A record can understate what the reader then walks; count the headers themselves.
        long most = declared;
        foreach (ulong start in starts)
        {
            long counted = 0;
            ulong at = start;
            while (counted <= limit && length >= Header && at <= (ulong)(length - Header))
            {
                file.Position = (long)at;
                await file.ReadExactlyAsync(block.AsMemory(0, Header), ct).ConfigureAwait(false);
                if (BinaryPrimitives.ReadUInt32LittleEndian(block) != 0x02014B50)
                    break;
                counted++;
                at += (ulong)Header
                    + BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(28))
                    + BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(30))
                    + BinaryPrimitives.ReadUInt16LittleEndian(block.AsSpan(32));
            }

            most = Math.Max(most, counted);
        }

        return most;
    }

    private static string Root(string directory)
    {
        string full = Path.GetFullPath(directory);
        Directory.CreateDirectory(full);
        return Path.EndsInDirectorySeparator(full) ? full : full + Path.DirectorySeparatorChar;
    }

    private static void Empty(string root)
    {
        if (!Directory.Exists(root))
            return;
        foreach (string directory in Directory.EnumerateDirectories(root))
            Directory.Delete(directory, recursive: true);
        foreach (string file in Directory.EnumerateFiles(root))
            File.Delete(file);
    }

    private static ArchiveExtraction Refused(ArchiveRefusal refusal, string reason) => new(false, 0, 0, refusal, reason);

    // Entry names are untrusted and go to the verbose log: no control characters, bounded length.
    private static string Printable(string name)
    {
        var builder = new StringBuilder(Math.Min(name.Length, 200));
        foreach (char c in name.Length > 200 ? name[..200] : name)
            builder.Append(c < ' ' || c == '\u007F' ? '?' : c);
        return builder.ToString();
    }

    private static string Size(long bytes) =>
        bytes % (1024 * 1024) == 0
            ? string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024 * 1024)} MiB")
            : string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes");
}

/// <summary>The limits of Spec 052 §7.3; tests pass smaller ones.</summary>
/// <param name="ReadBytes">The most read from the stream.</param>
/// <param name="Entries">The most zip entries or gzip members.</param>
/// <param name="ExtractedBytes">The most written in total.</param>
/// <param name="MemberBytes">The most one gzip member may inflate to.</param>
internal sealed record ArchiveLimits(long ReadBytes, int Entries, long ExtractedBytes, long MemberBytes)
{
    public static ArchiveLimits Default { get; } = new(
        BackfillArchive.MaxReadBytes, BackfillArchive.MaxEntries, BackfillArchive.MaxExtractedBytes, BackfillArchive.MaxMemberBytes);
}
