// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Providers.Backfill;

/// <summary>
/// The CRC-32 of zip and gzip (IEEE 802.3, reflected). Here rather than <c>System.IO.Hashing</c>,
/// which is a package, so the archive checks don't add a dependency.
/// </summary>
internal struct Crc32
{
    private static readonly uint[] Table = BuildTable();

    private uint _value;

    public Crc32() => _value = 0xFFFF_FFFFu;

    /// <summary>The checksum of everything appended so far.</summary>
    public readonly uint Value => ~_value;

    public void Append(ReadOnlySpan<byte> data)
    {
        uint crc = _value;
        foreach (byte b in data)
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        _value = crc;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB8_8320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }

        return table;
    }
}
