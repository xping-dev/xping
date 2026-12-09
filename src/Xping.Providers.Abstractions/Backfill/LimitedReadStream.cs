// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Backfill;

/// <summary>
/// Reads a stream up to a limit, with an exact mode for gzip members: while
/// <see cref="OneByteAtATime"/> is set each read returns at most one byte, so a
/// <see cref="System.IO.Compression.DeflateStream"/> stops on the last byte of its data and the
/// member's trailer is read from where it starts (no public API reports how much it consumed).
/// </summary>
internal sealed class LimitedReadStream(Stream source, long limit) : Stream
{
    private readonly byte[] _buffer = new byte[64 * 1024];
    private int _position;
    private int _length;
    private long _pulled;

    /// <summary>Whether a read returns at most one byte.</summary>
    public bool OneByteAtATime { get; set; }

    /// <summary>Whether the limit was passed; the read that passed it threw.</summary>
    public bool LimitExceeded { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    /// <summary>The next byte, or -1 at the end.</summary>
    /// <param name="ct">Cancels the read.</param>
    /// <returns>The byte.</returns>
    public async ValueTask<int> ReadByteAsync(CancellationToken ct)
    {
        if (_position == _length && !await FillAsync(ct).ConfigureAwait(false))
            return -1;
        return _buffer[_position++];
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (buffer.IsEmpty)
            return 0;
        if (_position == _length && !await FillAsync(cancellationToken).ConfigureAwait(false))
            return 0;
        return Take(buffer.Span);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty)
            return 0;
        if (_position == _length)
        {
            int read = source.Read(_buffer);
            if (!Pulled(read))
                return 0;
        }

        return Take(buffer);
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private async ValueTask<bool> FillAsync(CancellationToken ct) =>
        Pulled(await source.ReadAsync(_buffer, ct).ConfigureAwait(false));

    private bool Pulled(int read)
    {
        if (read <= 0)
            return false;
        _pulled += read;
        if (_pulled > limit)
        {
            LimitExceeded = true;
            throw new IOException("The stream is over its limit.");
        }

        _position = 0;
        _length = read;
        return true;
    }

    private int Take(Span<byte> destination)
    {
        int count = Math.Min(destination.Length, _length - _position);
        if (OneByteAtATime)
            count = Math.Min(count, 1);
        _buffer.AsSpan(_position, count).CopyTo(destination);
        _position += count;
        return count;
    }
}
