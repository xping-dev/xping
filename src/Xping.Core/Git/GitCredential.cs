// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Core.Git;

/// <summary>
/// A credential for git over HTTPS, sent as an <c>Authorization</c> header (Spec 026 §4.2). Never
/// printed: <see cref="ToString"/> gives <c>***</c>.
/// </summary>
public sealed class GitCredential
{
    private GitCredential(string header, IReadOnlyList<string> secretForms)
    {
        Header = header;
        SecretForms = secretForms;
    }

    /// <summary>The <c>Authorization: …</c> header git sends. Holds the secret: never log it.</summary>
    public string Header { get; }

    /// <summary>Every form the secret takes in transit: the raw secret and the header value, for redaction.</summary>
    public IReadOnlyList<string> SecretForms { get; }

    /// <summary>HTTP Basic: <c>base64(user:secret)</c>.</summary>
    /// <param name="user">The user name the provider expects; may be empty (an Azure DevOps PAT).</param>
    /// <param name="secret">The token.</param>
    /// <returns>The credential.</returns>
    public static GitCredential Basic(string user, string secret)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrEmpty(secret);
        string encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(user + ":" + secret));
        return new GitCredential("Authorization: Basic " + encoded, [secret, encoded]);
    }

    /// <summary>A bearer token: <c>Authorization: Bearer &lt;secret&gt;</c>.</summary>
    /// <param name="secret">The token.</param>
    /// <returns>The credential.</returns>
    public static GitCredential Bearer(string secret)
    {
        ArgumentException.ThrowIfNullOrEmpty(secret);
        return new GitCredential("Authorization: Bearer " + secret, [secret]);
    }

    /// <summary>Never the secret.</summary>
    /// <returns><c>***</c>.</returns>
    public override string ToString() => "***";
}

/// <summary>
/// Where history lives and how to reach it (Spec 026 §3.1, §8). The URL never holds a user name
/// or token.
/// </summary>
/// <param name="Url">The history repository's clone URL, <c>https</c> or <c>http</c>.</param>
/// <param name="Read">The credential for reads; null: anonymous.</param>
/// <param name="Write">The writer credential, for the fetch and the push of every write.</param>
/// <param name="PushOptions">Each sent as <c>git push -o &lt;option&gt;</c> (GitLab's <c>ci.skip</c>).</param>
public sealed record GitHistoryRemote(Uri Url, GitCredential? Read, GitCredential? Write, IReadOnlyList<string> PushOptions);
