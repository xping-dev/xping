// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.History.Projection;

namespace Xping.History.Tests.Projection;

public sealed class FailureExcerptTests
{
    public static TheoryData<string, string> Secrets { get; } = new()
    {
        { "DB_PASSWORD=hunter2", "hunter2" },
        { "access_token=abc", "abc" },
        { "id_token: x", "x" },
        { "github_token=gho_plantedvalue", "plantedvalue" },
        { "dbPassword=hunter", "hunter" },
        { "accessToken=abc", "abc" },
        { "refreshToken: x", "x" },
        { "authToken=x", "x" },
        { "token: Bearer abc123def456ghi", "abc123def456ghi" },
        { "Authorization: Basic dXNlcjpwYXNzd29yZA==", "dXNlcjpwYXNzd29yZA" },
        { "pwd='quoted value'", "quoted value" },
        { "Server=db;User Id=sa;Password=\"p@ss word\";", "p@ss word" },
        { "https://sig=abc%2Fdef&se=2026", "abc%2Fdef" },
        { "AccountKey=Zm9vYmFy;EndpointSuffix=core", "Zm9vYmFy" },
        { "connect https://bob:s3cr3tpw@example.com/repo", "s3cr3tpw" },
        { "-----BEGIN RSA PRIVATE KEY-----\nMIIEowPlanted\nmore\n-----END RSA PRIVATE KEY----- after", "MIIEowPlanted" },
        { "-----BEGIN PRIVATE KEY-----\nMIIEvPlantedCut", "MIIEvPlantedCut" },
        { "used ghp_abcdefghijklmnopqrstuvwxyzABCDEFGHIJ for push", "ghp_abcdefghijklmnopqrstuvwxyzABCDEFGHIJ" },
        { "used github_pat_11ABCDEFG0123456789_abcdefghijk now", "github_pat_11ABCDEFG0123456789_abcdefghijk" },
        { "used glpat-abcdefghij0123456789xy now", "glpat-abcdefghij0123456789xy" },
        { "key AKIAIOSFODNN7EXAMPLE now", "AKIAIOSFODNN7EXAMPLE" },
        { "jwt eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxIn0.c2lnbmF0dXJl now", "eyJhbGciOiJIUzI1NiJ9" },
        { "slack xoxb-1234567890-abcdefghij now", "xoxb-1234567890-abcdefghij" },
        { "key Zm9vYmFyYmF6cXV4Zm9vYmFyYmF6cXV4Zm9vYmFyYmF6cXV4MTIz== now", "Zm9vYmFyYmF6cXV4Zm9vYmFyYmF6cXV4Zm9vYmFyYmF6cXV4MTIz" },
    };

    [Theory]
    [MemberData(nameof(Secrets))]
    public void EachRedactionPatternMasksItsSecret(string input, string secret)
    {
        string message = "Request failed: " + input + " (end)";

        string redacted = SecretScrubber.FailureExcerpts.Scrub(message);
        string excerpt = FailureExcerpt.Of(message)!;

        Assert.Contains(SecretScrubber.Placeholder, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, excerpt, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("request failed: ", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyValueRedactionKeepsTheKey()
    {
        Assert.Equal("DB_PASSWORD=<secret>; next", SecretScrubber.FailureExcerpts.Scrub("DB_PASSWORD=hunter2; next"));
        Assert.Equal("signature=fine", SecretScrubber.FailureExcerpts.Scrub("signature=fine"));
    }

    // A key prefix loop in front of the keyword backtracks quadratically over a long word run:
    // minutes for this one.
    [Fact(Timeout = 10_000)]
    public async Task ALongWordRunIsRedactedInLinearTime()
    {
        string message = "payload " + new string('a', 500_000) + " then db_connection_PASSWORD=hunter2 end";

        string redacted = await Task.Run(() => SecretScrubber.FailureExcerpts.Scrub(message), TestContext.Current.CancellationToken);
        string? excerpt = await Task.Run(() => FailureExcerpt.Of(message), TestContext.Current.CancellationToken);

        // The long run is a base64-like secret.
        Assert.Equal("payload <secret> then db_connection_PASSWORD=<secret> end", redacted);
        Assert.Equal("payload <secret> then db_connection_password=<secret> end", excerpt);
    }

    [Fact]
    public void TheExcerptIsNormalized()
    {
        Assert.Equal(
            "expected <num> at <path> but got <guid>",
            FailureExcerpt.Of("Expected   42 at /home/u/src/a.cs\r\nbut got 3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93"));
        Assert.Null(FailureExcerpt.Of("   "));
        Assert.Null(FailureExcerpt.Of(null));
    }

    [Fact]
    public void AShortExcerptIsNotCut()
    {
        string text = string.Concat(Enumerable.Repeat("ab ", 66)) + "ab";

        Assert.Equal(text, FailureExcerpt.Of(text));
        Assert.Equal(FailureExcerpt.MaxLength, text.Length);
    }

    [Fact]
    public void TheExcerptCutKeepsSurrogatePairs()
    {
        // 198 units of text, then a pair at 198-199: keeping 199 units would split it. One unit
        // shorter, the pair sits at 197-198 and fits whole.
        string prefix = string.Concat(Enumerable.Repeat("ab ", 66));
        string tail = string.Concat(Enumerable.Repeat(" more", 20));
        string split = prefix + "\U0001F600" + tail;
        string whole = prefix[..^1] + "\U0001F600" + tail;

        string cut = FailureExcerpt.Of(split)!;
        string kept = FailureExcerpt.Of(whole)!;

        Assert.Equal(prefix + "…", cut);
        Assert.Equal(prefix[..^1] + "\U0001F600…", kept);
        Assert.Equal(FailureExcerpt.MaxLength, kept.Length);
        Assert.All(cut, c => Assert.False(char.IsHighSurrogate(c)));
    }
}
