// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Xping.Testing;
using Xping.Testing.Providers;

namespace Xping.Providers.GitLab.Tests.Context;

/// <summary>The reader over what GitLab really sets: the fixtures recorded by Spec 049 §3.</summary>
public sealed partial class RecordedContextTests
{
    private const string Provider = "gitlab";

    // The scrub's fixed user ids (Spec 049 §3.2); accounts no names-file line lists get 6 to 9.
    private static readonly Dictionary<string, long> Accounts = new(StringComparer.Ordinal)
    {
        ["maintainer"] = 1,
        ["contributor"] = 2,
        ["xping-bot"] = 3,
        ["xping-read-bot"] = 4,
        ["xping-history-bot"] = 5,
    };

    // Accounts GitLab runs: their logins are kept, their ids are numbered.
    private static readonly HashSet<string> GitLabAccounts = new(StringComparer.Ordinal) { "GitLabDuo" };

    private static readonly string[] DeniedKeys =
    [
        "CI_JOB_TOKEN", "CI_BUILD_TOKEN", "CI_REPOSITORY_URL", "CI_REGISTRY_PASSWORD", "CI_DEPENDENCY_PROXY_PASSWORD", "CI_DEPLOY_PASSWORD",
    ];

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static TheoryData<string> Recorded => [.. FakeEnvironment.RecordedNames(Provider)];

    public static TheoryData<string> ScrubbedFiles =>
    [
        .. FakeEnvironment.RecordedNames(Provider)
            .Select(name => name + "/env")
            .Concat(Directory.GetFiles(RepositoryPaths.Combine("samples", "providers", Provider, "api")).Select(file => "api/" + Path.GetFileName(file))),
    ];

    [Theory]
    [MemberData(nameof(Recorded))]
    public void EveryRecordedFixtureReadsAsExpected(string fixture)
    {
        ProviderContextRead read = new GitLabAdapter().ReadContext(FakeEnvironment.Fixture(Provider, fixture));

        Assert.Empty(read.Diagnostics);
        Assert.Equal(File.ReadAllText(FakeEnvironment.File(Provider, fixture, "expected.json")), Serialize(read.Context));
    }

    [Theory]
    [MemberData(nameof(ScrubbedFiles))]
    public void TheFixturesAreScrubbed(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string text = File.ReadAllText(RepositoryPaths.Combine("samples", "providers", Provider, file));

        Assert.DoesNotMatch(TokenShape(), text);
        Assert.DoesNotMatch(Jwt(), text);
        Assert.All(Email().Matches(text), email => Assert.True(
            email.Value.EndsWith("@example.com", StringComparison.Ordinal) || email.Value == "git@gitlab.com",
            $"An email is left: {email.Value}"));

        if (file.EndsWith(".json", StringComparison.Ordinal))
        {
            using JsonDocument json = JsonDocument.Parse(text);
            AssertAccounts(json.RootElement);
            return;
        }

        IReadOnlyDictionary<string, string> env = FakeEnvironment.Parse(text.Split('\n'), jsonStrings: true);
        Assert.DoesNotContain(env.Keys, key => DeniedKeys.Contains(key) || key.StartsWith("CI_JOB_JWT", StringComparison.Ordinal));
        if (env.TryGetValue("CI_RUNNER_SHORT_TOKEN", out string? runnerToken))
            Assert.Equal("xxxxxxxx", runnerToken);
        Assert.InRange(long.Parse(env["GITLAB_USER_ID"], System.Globalization.CultureInfo.InvariantCulture), 1, 9);
        Assert.Contains(env["GITLAB_USER_LOGIN"], (IEnumerable<string>)Accounts.Keys);
        Assert.Equal(env["GITLAB_USER_LOGIN"], env["GITLAB_USER_NAME"]);

        foreach ((string key, string value) in env.Where(v => v.Key.EndsWith("_SHA", StringComparison.Ordinal)))
        {
            Assert.True(
                value.Length == 0 || Sha().IsMatch(value) || (key == "CI_COMMIT_SHORT_SHA" && ShortSha().IsMatch(value)),
                $"{key} has another shape: {value}");
        }
    }

    [Fact]
    public void AMultiLineValueRoundTrips()
    {
        string[] lines = ["CI_MERGE_REQUEST_DESCRIPTION=\"Fixes the cart.\\n\\nSkip: flaky\"", "CI_MERGE_REQUEST_TITLE=a = b  c"];

        Dictionary<string, string> gitLab = FakeEnvironment.Parse(lines, jsonStrings: true);
        Dictionary<string, string> other = FakeEnvironment.Parse(lines, jsonStrings: false);

        Assert.Equal("Fixes the cart.\n\nSkip: flaky", gitLab["CI_MERGE_REQUEST_DESCRIPTION"]);
        Assert.Equal("a = b  c", gitLab["CI_MERGE_REQUEST_TITLE"]);
        Assert.Equal("\"Fixes the cart.\\n\\nSkip: flaky\"", other["CI_MERGE_REQUEST_DESCRIPTION"]);
    }

    [Theory]
    [InlineData("parallel-1")]
    [InlineData("parallel-2")]
    [InlineData("matrix-1")]
    [InlineData("matrix-2")]
    public void TheJobNameParseAgreesWithTheGroupName(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture(Provider, fixture);

        Assert.Equal(env.GetVariable("CI_JOB_GROUP_NAME"), new GitLabAdapter().ReadContext(env).Context.Job?.Name);
    }

    /// <summary>Rewrites every <c>expected.json</c>; review the diff by hand.</summary>
    [Fact(Explicit = true)]
    public void RegenerateRecordedContexts()
    {
        foreach (string fixture in FakeEnvironment.RecordedNames(Provider))
        {
            ProviderContext context = new GitLabAdapter().ReadContext(FakeEnvironment.Fixture(Provider, fixture)).Context;
            File.WriteAllText(FakeEnvironment.File(Provider, fixture, "expected.json"), Serialize(context));
        }
    }

    private static string Serialize(ProviderContext context)
    {
        JsonObject json = JsonSerializer.SerializeToNode(context, Options)!.AsObject();

        // ProviderContextSource derives them; the reader doesn't (Spec 008 §3.1).
        json.Remove("capabilities");
        return json.ToJsonString(Options) + "\n";
    }

    // Every user object (one with a username) is a placeholder account with its id, or one GitLab runs.
    private static void AssertAccounts(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in element.EnumerateArray())
                AssertAccounts(item);
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
            return;

        if (element.TryGetProperty("username", out JsonElement username) && element.TryGetProperty("id", out JsonElement id))
        {
            string login = username.GetString()!;
            long number = id.GetInt64();
            if (Accounts.TryGetValue(login, out long placeholder))
                Assert.Equal(placeholder, number);
            else
                Assert.True(GitLabAccounts.Contains(login) && number is >= 6 and <= 9, $"An account is left: {login} ({number})");

            if (element.TryGetProperty("avatar_url", out JsonElement avatar) && avatar.ValueKind == JsonValueKind.String)
                Assert.Equal(string.Empty, avatar.GetString());
        }

        foreach (JsonProperty property in element.EnumerateObject())
            AssertAccounts(property.Value);
    }

    [GeneratedRegex(@"gitlab-ci-token:|glpat-|glcbt-|glrt-|glptt-|gldt-", RegexOptions.CultureInvariant)]
    private static partial Regex TokenShape();

    // Spec 048 §3.4: a JWT's base64 JSON header.
    [GeneratedRegex(@"eyJ[A-Za-z0-9_-]{8,}\.", RegexOptions.CultureInvariant)]
    private static partial Regex Jwt();

    [GeneratedRegex(@"[A-Za-z0-9._+-]+@[A-Za-z0-9-]+\.[A-Za-z0-9.-]*[A-Za-z0-9]", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha();

    [GeneratedRegex("^[0-9a-f]{8,}$", RegexOptions.CultureInvariant)]
    private static partial Regex ShortSha();
}
