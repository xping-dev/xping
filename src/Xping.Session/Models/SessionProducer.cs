// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Shared;

namespace Xping.Session.Models;

/// <summary>What wrote a session file.</summary>
/// <param name="Name">For example <c>xping-sdk-dotnet</c>, <c>xping-import-junit</c>.</param>
/// <param name="Version">The producer's version.</param>
public sealed record SessionProducer(string Name, string Version)
{
    /// <summary>The producer name of sessions recorded by the Xping .NET SDK.</summary>
    public const string SdkDotnet = "xping-sdk-dotnet";

    /// <summary>The producer name of sessions imported from a JUnit XML file.</summary>
    public const string ImportJunit = "xping-import-junit";

    /// <summary>The producer name of sessions imported from a TRX file.</summary>
    public const string ImportTrx = "xping-import-trx";

    /// <summary>The producer name of this library, the default.</summary>
    public const string SessionLibrary = "xping-session";

    /// <summary>The default: this library, at its own version.</summary>
    public static SessionProducer ThisLibrary { get; } = new(SessionLibrary, XpingVersion.Current);
}
