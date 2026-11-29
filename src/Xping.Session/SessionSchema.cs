// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Session;

/// <summary>
/// Facts about the canonical session schema (<c>schema/session.schema.json</c>).
/// </summary>
/// <remarks>
/// Within a major, changes are additive only: readers read any minor of their major and refuse a
/// newer major. Files without a valid <c>schemaVersion</c> (the pilot SDK's) are not read.
/// </remarks>
public static class SessionSchema
{
    /// <summary>The schema version this library writes, as <c>major.minor</c>.</summary>
    public const string Current = "1.0";

    /// <summary>The major version of <see cref="Current"/>: the only major this library reads.</summary>
    public const int CurrentMajor = 1;
}
