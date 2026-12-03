// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Reporters.Json;

/// <summary>Limits for <see cref="CheckResultReader"/> (Spec 007 §9).</summary>
public sealed record CheckResultReadOptions
{
    /// <summary>The default <see cref="MaxBytes"/>: 8 MiB.</summary>
    public const long DefaultMaxBytes = 8L * 1024 * 1024;

    /// <summary>The deepest nesting read; deeper is <c>XPD015</c>.</summary>
    public const int MaxDepth = 32;

    /// <summary>The longest string kept, in UTF-16 code units; longer ones are cut with <c>…</c>.</summary>
    public const int MaxStringLength = 1000;

    /// <summary>The default options.</summary>
    public static CheckResultReadOptions Default { get; } = new();

    /// <summary>The largest file read, in bytes; larger is <c>XPD015</c>.</summary>
    public long MaxBytes { get; init; } = DefaultMaxBytes;
}
