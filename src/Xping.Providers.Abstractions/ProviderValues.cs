// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Environment;

namespace Xping.Providers;

/// <summary>
/// Value parsing the provider readers share (§4.4): a value of the wrong shape reads as
/// <see langword="null"/>.
/// </summary>
/// <remarks>TODO(spec 008 phase 2): folds into <c>ProviderEnvironment</c> with the full readers.</remarks>
internal static class ProviderValues
{
    /// <summary>Whether a marker variable is set to <c>true</c>, ignoring case.</summary>
    public static bool IsTrue(IEnvironmentVariableProvider env, string variable) =>
        string.Equals(env.GetVariable(variable)?.Trim(), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>An absolute <c>http</c> or <c>https</c> URL, else <see langword="null"/>.</summary>
    public static Uri? HttpUrl(string? value) =>
        Uri.TryCreate(value?.Trim(), UriKind.Absolute, out Uri? uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            ? uri
            : null;
}
