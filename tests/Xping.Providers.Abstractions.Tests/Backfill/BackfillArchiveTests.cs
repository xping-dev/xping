// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Xping.Providers.Backfill;

namespace Xping.Providers.Abstractions.Tests.Backfill;

public sealed class BackfillArchiveTests : IDisposable
{
    private const int UnixSymlink = 0xA1FF;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "xping-archive-tests-" + Guid.NewGuid().ToString("N"));

    private string Directory => Path.Combine(_root, "job");

    public void Dispose()
    {
        if (System.IO.Directory.Exists(_root))
            System.IO.Directory.Delete(_root, recursive: true);
    }

    [Fact]
    public async Task AZipIsExtracted()
    {
        byte[] zip = Zip(
            ("results/", null),
            ("results/a.xml", "<testsuite/>"),
            ("results\\nested\\b.trx", "<TestRun/>"),
            ("session.json", "{}"));

        ArchiveExtraction result = await Extract(zip);

        Assert.Equal(new ArchiveExtraction(true, 3, 24, null, null), result);
        Assert.Equal("<testsuite/>", await File.ReadAllTextAsync(Path.Combine(Directory, "results", "a.xml"), TestContext.Current.CancellationToken));
        Assert.Equal("<TestRun/>", await File.ReadAllTextAsync(Path.Combine(Directory, "results", "nested", "b.trx"), TestContext.Current.CancellationToken));
        Assert.Equal("{}", await File.ReadAllTextAsync(Path.Combine(Directory, "session.json"), TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("/etc/x")]
    [InlineData("\\etc\\x")]
    [InlineData("C:\\x")]
    [InlineData("C:x")]
    [InlineData("a//x")]
    [InlineData("./x")]
    [InlineData("a\u0001b")]
    [InlineData("symlink")]
    [InlineData("duplicate")]
    [InlineData("duplicate-in-another-case")]
    [InlineData("file-as-directory")]
    [InlineData("duplicate-in-another-normal-form")]
    [InlineData("a.xml:stream")]
    [InlineData("a.xml.")]
    [InlineData("dir /a.xml")]
    public async Task AHostileEntryIsRefused(string entry)
    {
        byte[] zip = entry switch
        {
            "symlink" => ZipWithModes(("ok.xml", "<a/>", 0), ("link", "/etc/passwd", UnixSymlink)),
            "duplicate" => Zip(("a.xml", "<a/>"), ("a.xml", "<b/>")),
            "duplicate-in-another-case" => Zip(("a.xml", "<a/>"), ("A.XML", "<b/>")),
            "duplicate-in-another-normal-form" => Zip(("café.xml", "<a/>"), ("café.xml", "<b/>")),
            "file-as-directory" => Zip(("a", "x"), ("a/b.xml", "<a/>")),
            _ => Zip(("ok.xml", "<a/>"), (entry, "x")),
        };

        ArchiveExtraction result = await Extract(zip);

        Assert.False(result.Extracted);
        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
        Assert.DoesNotContain('\u0001', result.Reason!);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
        Assert.False(File.Exists(Path.Combine(_root, "x")));
    }

    [Fact]
    public async Task AnEntryUnderAFileInAnotherNormalFormIsRefusedBeforeWriting()
    {
        // NFC "é" is a file; NFD "é" is the second entry's parent. APFS folds the two, ext4
        // doesn't, so only the name check makes the archive read alike on both.
        byte[] zip = Zip(("é", "x"), ("é/b.xml", "<a/>"));

        ArchiveExtraction result = await Extract(zip);

        Assert.False(result.Extracted);
        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
        Assert.Contains("inside the file", result.Reason!, StringComparison.Ordinal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task TheSizeIsCountedNotTrusted()
    {
        // The header says 10 bytes; the data inflates to 4 000. Taking the header's word would
        // extract it; counting what is written finds the mismatch.
        byte[] zip = Zip(("a.xml", new string('a', 4000)));
        PatchEntry(zip, "a.xml", uncompressedSize: 10);

        ArchiveExtraction result = await Extract(zip);

        Assert.False(result.Extracted);
        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task TheExtractedTotalIsCountedAcrossEntries()
    {
        byte[] zip = Zip(("a.xml", new string('a', 600)), ("b.xml", new string('b', 600)));

        ArchiveExtraction result = await Extract(zip, Limits with { ExtractedBytes = 1000 });

        Assert.False(result.Extracted);
        Assert.Equal(ArchiveRefusal.Limit, result.Refusal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task AnEntryWhoseHeaderOverstatesItsSizeIsRefused()
    {
        byte[] zip = Zip(("a.xml", "<a/>"));
        PatchEntry(zip, "a.xml", uncompressedSize: 1_000_000);

        ArchiveExtraction result = await Extract(zip);

        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
    }

    [Fact]
    public async Task TooManyEntriesIsRefused()
    {
        byte[] zip = Zip(("a", "1"), ("b", "2"), ("c", "3"), ("d", "4"));

        ArchiveExtraction result = await Extract(zip, Limits with { Entries = 3 });

        Assert.False(result.Extracted);
        Assert.Equal(ArchiveRefusal.Limit, result.Refusal);
    }

    [Fact]
    public async Task EntriesAreCountedBeforeTheZipReaderLoadsThem()
    {
        // The end-of-central-directory record claims one entry; the directory lists four. The
        // headers are counted, so the record's word doesn't let the reader load them all.
        byte[] zip = Zip(("a", "1"), ("b", "2"), ("c", "3"), ("d", "4"));
        int end = zip.Length - 22;
        Assert.Equal(0x06054B50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end)));
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(end + 8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(end + 10), 1);

        ArchiveExtraction result = await Extract(zip, Limits with { Entries = 3 });

        Assert.Equal(ArchiveRefusal.Limit, result.Refusal);
    }

    [Fact]
    public async Task AMisleadingZip64RecordDoesNotHideTheEntriesTheReaderWalks()
    {
        // The EOCD isn't saturated, so the reader ignores zip64 and walks the four headers from the
        // EOCD's offset. A zip64 record before it claims one entry at offset 0 (a local header).
        byte[] zip = Zip(("a", "1"), ("b", "2"), ("c", "3"), ("d", "4"));
        int end = zip.Length - 22;
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(end + 8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(end + 10), 1);

        Assert.Equal(4, await CountAsync(WithZip64(zip, count: 1, start: 0)));
    }

    [Fact]
    public async Task ASaturatedEocdTakesZip64sCount()
    {
        // A writer that forces zip64 on a small archive: the EOCD holds the sentinels, zip64 the values.
        byte[] zip = Zip(("a", "1"), ("b", "2"), ("c", "3"));
        int end = zip.Length - 22;
        uint start = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(end + 16));
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(end + 8), ushort.MaxValue);
        BinaryPrimitives.WriteUInt16LittleEndian(zip.AsSpan(end + 10), ushort.MaxValue);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(end + 16), uint.MaxValue);

        Assert.Equal(3, await CountAsync(WithZip64(zip, count: 3, start: start)));
    }

    // Puts a zip64 record and its locator before the EOCD.
    private static byte[] WithZip64(byte[] zip, ulong count, ulong start)
    {
        int end = zip.Length - 22;
        byte[] record = new byte[56];
        BinaryPrimitives.WriteUInt32LittleEndian(record, 0x06064B50);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(4), 44);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(24), count);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), count);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(48), start);
        byte[] locator = new byte[20];
        BinaryPrimitives.WriteUInt32LittleEndian(locator, 0x07064B50);
        BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), (ulong)end);
        BinaryPrimitives.WriteUInt32LittleEndian(locator.AsSpan(16), 1);
        return [.. zip.AsSpan(0, end), .. record, .. locator, .. zip.AsSpan(end)];
    }

    private static async Task<long> CountAsync(byte[] zip)
    {
        string path = Path.Combine(Path.GetTempPath(), "xping-zip64-" + Guid.NewGuid().ToString("N") + ".zip");
        try
        {
            await File.WriteAllBytesAsync(path, zip, TestContext.Current.CancellationToken);
            await using FileStream file = File.OpenRead(path);
            return await BackfillArchive.CountEntriesAsync(file, 3, TestContext.Current.CancellationToken);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task AFileTheDirectoryAlreadyHoldsIsCorruptNotAnError()
    {
        // Stands in for two names the filesystem folds into one in a way the name checks don't know.
        System.IO.Directory.CreateDirectory(Directory);
        await File.WriteAllTextAsync(Path.Combine(Directory, "junit-1.xml"), "stale", TestContext.Current.CancellationToken);

        ArchiveExtraction gzip = await ExtractGzip(Member("<a/>"));

        Assert.Equal(ArchiveRefusal.Corrupt, gzip.Refusal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));

        await File.WriteAllTextAsync(Path.Combine(Directory, "a.xml"), "stale", TestContext.Current.CancellationToken);
        ArchiveExtraction zip = await Extract(Zip(("a.xml", "<a/>")));

        Assert.Equal(ArchiveRefusal.Corrupt, zip.Refusal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task ACancelledGzipLeavesTheDirectoryEmpty()
    {
        byte[] first = Member("<a/>");
        byte[] gzip = [.. first, .. Member("<b/>")];
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        int filesWhenCancelled = -1;
        using var stream = new CancellingStream(gzip, first.Length + 3, () =>
        {
            filesWhenCancelled = System.IO.Directory.EnumerateFiles(Directory).Count();
            cts.Cancel();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            BackfillArchive.ExtractGzipAsync(stream, Directory, "junit", cts.Token));

        Assert.Equal(1, filesWhenCancelled);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task AWriteFailureThatIsNotAClashIsRethrownAndEmptiesTheDirectory()
    {
        // A file name longer than any filesystem allows: create fails with nothing in the way, as a
        // read-only or full disk does. That is not the archive's fault, so it is not Corrupt.
        byte[] gzip = [.. Member("<a/>")];
        string prefix = new('j', 300);
        using var stream = new MemoryStream(gzip);

        await Assert.ThrowsAnyAsync<IOException>(() =>
            BackfillArchive.ExtractGzipAsync(stream, Directory, prefix, Limits, TestContext.Current.CancellationToken));

        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task ACancelledZipLeavesTheDirectoryEmpty()
    {
        // The zip is read whole before an entry is written, so a file left in the directory stands
        // in for a half-written one.
        System.IO.Directory.CreateDirectory(Directory);
        await File.WriteAllTextAsync(Path.Combine(Directory, "half.xml"), "<a", TestContext.Current.CancellationToken);
        byte[] zip = Zip(("a.xml", "<a/>"));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        using var stream = new CancellingStream(zip, zip.Length / 2, cts.Cancel);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => BackfillArchive.ExtractAsync(stream, Directory, cts.Token));

        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task AStreamOverTheReadLimitIsRefused()
    {
        byte[] zip = Zip(("a", new string('a', 10)));

        ArchiveExtraction result = await Extract(zip, Limits with { ReadBytes = zip.Length - 1 });

        Assert.Equal(ArchiveRefusal.Limit, result.Refusal);
    }

    [Theory]
    [InlineData("not a zip")]
    [InlineData("")]
    public async Task AStreamThatIsNotAZipIsCorrupt(string content)
    {
        ArchiveExtraction result = await Extract(Encoding.UTF8.GetBytes(content));

        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
    }

    [Fact]
    public async Task AZipWithoutFilesIsCorrupt()
    {
        ArchiveExtraction result = await Extract(Zip(("empty/", null)));

        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task ARefusedArchiveLeavesTheDirectoryEmpty()
    {
        // The first two entries are written before the third fails its CRC.
        byte[] zip = Zip(("dir/a.xml", "<a/>"), ("b.xml", "<b/>"), ("c.xml", "<c/>"));
        PatchEntry(zip, "c.xml", crc: 0xDEADBEEF);

        ArchiveExtraction result = await Extract(zip);

        Assert.Equal(new ArchiveExtraction(false, 0, 0, ArchiveRefusal.Corrupt, result.Reason), result);
        Assert.Contains("CRC", result.Reason!, StringComparison.Ordinal);
        Assert.True(System.IO.Directory.Exists(Directory));
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task GzipMembersSplitExactly()
    {
        string first = "<testsuite name=\"one\"/>";
        string second = string.Concat(Enumerable.Range(0, 20_000).Select(i => i.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        string third = string.Empty;
        byte[] gzip = [.. Member(first), .. Member(second), .. Member(third)];

        ArchiveExtraction result = await ExtractGzip(gzip);

        Assert.True(result.Extracted, result.Reason);
        Assert.Equal(3, result.Files);
        Assert.Equal(first.Length + second.Length, result.Bytes);
        Assert.Equal(first, await File.ReadAllTextAsync(Path.Combine(Directory, "junit-1.xml"), TestContext.Current.CancellationToken));
        Assert.Equal(second, await File.ReadAllTextAsync(Path.Combine(Directory, "junit-2.xml"), TestContext.Current.CancellationToken));
        Assert.Equal(third, await File.ReadAllTextAsync(Path.Combine(Directory, "junit-3.xml"), TestContext.Current.CancellationToken));
        Assert.Equal(3, System.IO.Directory.EnumerateFiles(Directory).Count());
    }

    [Fact]
    public async Task AGzipStreamWrittenByTheRuntimeIsRead()
    {
        using var buffer = new MemoryStream();
        await using (var gzip = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            await gzip.WriteAsync(Encoding.UTF8.GetBytes("<testsuites/>"), TestContext.Current.CancellationToken);

        ArchiveExtraction result = await ExtractGzip(buffer.ToArray());

        Assert.Equal(new ArchiveExtraction(true, 1, 13, null, null), result);
    }

    [Theory]
    [InlineData("bad-crc", ArchiveRefusal.Corrupt)]
    [InlineData("bad-length", ArchiveRefusal.Corrupt)]
    [InlineData("truncated-trailer", ArchiveRefusal.Corrupt)]
    [InlineData("truncated-data", ArchiveRefusal.Corrupt)]
    [InlineData("truncated-header", ArchiveRefusal.Corrupt)]
    [InlineData("trailing-garbage", ArchiveRefusal.Corrupt)]
    [InlineData("not-deflate", ArchiveRefusal.Corrupt)]
    [InlineData("reserved-flag", ArchiveRefusal.Corrupt)]
    [InlineData("damaged-data", ArchiveRefusal.Corrupt)]
    [InlineData("empty", ArchiveRefusal.Corrupt)]
    [InlineData("too-many-members", ArchiveRefusal.Limit)]
    [InlineData("member-too-large", ArchiveRefusal.Limit)]
    [InlineData("total-too-large", ArchiveRefusal.Limit)]
    [InlineData("stream-too-large", ArchiveRefusal.Limit)]
    public async Task AHostileGzipIsRefused(string kind, ArchiveRefusal refusal)
    {
        byte[] good = Member("<testsuite/>");
        byte[] gzip = kind switch
        {
            "bad-crc" => Patched(good, ^8, 0xFF),
            "bad-length" => Patched(good, ^4, 0xFF),
            "truncated-trailer" => good[..^3],
            "truncated-data" => good[..14],
            "truncated-header" => good[..5],
            "trailing-garbage" => [.. good, 0x00],
            "not-deflate" => Patched(good, 2, 7),
            "reserved-flag" => Patched(good, 3, 0x20),
            "damaged-data" => Patched(good, 10, 0xFF),
            "empty" => [],
            "too-many-members" => [.. good, .. good, .. good],
            "member-too-large" => Member(new string('a', 600)),
            "total-too-large" => [.. Member(new string('a', 400)), .. Member(new string('a', 400))],
            "stream-too-large" => [.. good, .. good, .. good, .. good],
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
        ArchiveLimits limits = Limits with { Entries = 2, MemberBytes = 500, ExtractedBytes = 700, ReadBytes = (good.Length * 3) + 1 };

        ArchiveExtraction result = await ExtractGzip(gzip, limits);

        Assert.False(result.Extracted);
        Assert.Equal(refusal, result.Refusal);
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task ARefusedGzipLeavesTheDirectoryEmpty()
    {
        byte[] gzip = [.. Member("<a/>"), .. Patched(Member("<b/>"), ^8, 0xFF)];

        ArchiveExtraction result = await ExtractGzip(gzip);

        Assert.Equal(ArchiveRefusal.Corrupt, result.Refusal);
        Assert.Contains("member 2", result.Reason!, StringComparison.Ordinal);
        Assert.True(System.IO.Directory.Exists(Directory));
        Assert.Empty(System.IO.Directory.EnumerateFileSystemEntries(Directory));
    }

    [Fact]
    public async Task TheMemberNameIsIgnored()
    {
        byte[] gzip = Member("<a/>", name: "../../evil.xml", comment: "a comment", extra: [1, 2, 3], headerCrc: true);

        ArchiveExtraction result = await ExtractGzip(gzip);

        Assert.True(result.Extracted, result.Reason);
        Assert.Equal(["junit-1.xml"], System.IO.Directory.EnumerateFiles(Directory).Select(Path.GetFileName));
        Assert.False(File.Exists(Path.Combine(_root, "evil.xml")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_root)!, "evil.xml")));
    }

    [Theory]
    [InlineData("../junit")]
    [InlineData("a/b")]
    [InlineData("..")]
    public async Task APrefixThatIsNotAFileNameIsAnError(string prefix)
    {
        using var stream = new MemoryStream(Member("<a/>"));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            BackfillArchive.ExtractGzipAsync(stream, Directory, prefix, TestContext.Current.CancellationToken));
    }

    private static ArchiveLimits Limits => ArchiveLimits.Default;

    private async Task<ArchiveExtraction> Extract(byte[] zip, ArchiveLimits? limits = null)
    {
        using var stream = new MemoryStream(zip);
        return await BackfillArchive.ExtractAsync(stream, Directory, limits ?? Limits, TestContext.Current.CancellationToken);
    }

    private async Task<ArchiveExtraction> ExtractGzip(byte[] gzip, ArchiveLimits? limits = null)
    {
        using var stream = new MemoryStream(gzip);
        return await BackfillArchive.ExtractGzipAsync(stream, Directory, "junit", limits ?? Limits, TestContext.Current.CancellationToken);
    }

    private static byte[] Zip(params (string Name, string? Content)[] entries) =>
        ZipWithModes([.. entries.Select(e => (e.Name, e.Content, 0))]);

    private static byte[] ZipWithModes(params (string Name, string? Content, int UnixMode)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string? content, int mode) in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name, CompressionLevel.Optimal);
                if (mode != 0)
                    entry.ExternalAttributes = mode << 16;
                if (content is null)
                    continue;
                using Stream stream = entry.Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
        }

        return buffer.ToArray();
    }

    // Rewrites an entry's CRC or uncompressed size in both its local header and the central directory.
    private static void PatchEntry(byte[] zip, string name, uint? crc = null, uint? uncompressedSize = null)
    {
        for (int at = 0; at + 46 <= zip.Length; at++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at)) != 0x02014B50)
                continue;
            int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(at + 28));
            if (Encoding.UTF8.GetString(zip, at + 46, nameLength) != name)
                continue;
            int local = (int)BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(at + 42));
            if (crc is { } c)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(at + 16), c);
                BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 14), c);
            }

            if (uncompressedSize is { } size)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(at + 24), size);
                BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(local + 22), size);
            }

            return;
        }

        throw new InvalidOperationException($"No entry '{name}'.");
    }

    // One RFC 1952 member, with the optional header fields GitLab's writer may set.
    private static byte[] Member(string content, string? name = null, string? comment = null, byte[]? extra = null, bool headerCrc = false)
    {
        byte[] data = Encoding.UTF8.GetBytes(content);
        byte flags = (byte)((headerCrc ? 0x02 : 0) | (extra is null ? 0 : 0x04) | (name is null ? 0 : 0x08) | (comment is null ? 0 : 0x10));
        var member = new List<byte> { 0x1F, 0x8B, 8, flags, 0, 0, 0, 0, 0, 3 };
        if (extra is not null)
        {
            member.Add((byte)extra.Length);
            member.Add(0);
            member.AddRange(extra);
        }

        foreach (string? field in (string?[])[name, comment])
        {
            if (field is null)
                continue;
            member.AddRange(Encoding.Latin1.GetBytes(field));
            member.Add(0);
        }

        if (headerCrc)
            member.AddRange([0, 0]);

        // DeflateStream writes nothing for no input; a member needs at least an empty final block.
        using var deflated = new MemoryStream();
        using (var deflate = new DeflateStream(deflated, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(data);
        member.AddRange(data.Length == 0 ? [0x03, 0x00] : deflated.ToArray());

        var crc = new Crc32();
        crc.Append(data);
        byte[] trailer = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(trailer, crc.Value);
        BinaryPrimitives.WriteUInt32LittleEndian(trailer.AsSpan(4), (uint)data.Length);
        member.AddRange(trailer);
        return [.. member];
    }

    private static byte[] Patched(byte[] bytes, Index at, byte value)
    {
        byte[] copy = [.. bytes];
        copy[at] ^= value == 0 ? (byte)1 : value;
        return copy;
    }

    // Returns one byte per read and calls cancel once a read reaches the given position, so
    // cancellation lands at a known point in the extraction.
    private sealed class CancellingStream(byte[] data, int cancelAt, Action cancel) : MemoryStream(data)
    {
        private bool _cancelled;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = await base.ReadAsync(buffer[..Math.Min(buffer.Length, 1)], cancellationToken);
            if (!_cancelled && Position >= cancelAt)
            {
                _cancelled = true;
                cancel();
            }

            return read;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }
}
