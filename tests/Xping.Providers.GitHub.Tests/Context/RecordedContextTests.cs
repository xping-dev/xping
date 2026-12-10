// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Xping.Testing;
using Xping.Testing.Providers;

namespace Xping.Providers.GitHub.Tests.Context;

/// <summary>The reader over what GitHub really sends: the fixtures recorded by Spec 047 §3.</summary>
public sealed partial class RecordedContextTests
{
    // Accounts GitHub owns, so the scrub keeps their logins and ids (Spec 047 §3.2).
    private static readonly Dictionary<string, long> GitHubAccounts = new(StringComparer.Ordinal)
    {
        ["github"] = 9919,
        ["github-actions[bot]"] = 41898282,
    };

    private static readonly Dictionary<string, long> Placeholders = new(StringComparer.Ordinal)
    {
        ["maintainer"] = 1,
        ["contributor"] = 2,
        ["xping-fixtures"] = 3,
    };

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        NewLine = "\n",
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static TheoryData<string> Recorded => [.. FakeEnvironment.RecordedNames("github")];

    public static TheoryData<string> ScrubbedFiles =>
    [
        .. FakeEnvironment.RecordedNames("github")
            .Select(name => name + "/event.json")
            .Concat(Directory.GetFiles(RepositoryPaths.Combine("samples", "providers", "github", "api")).Select(file => "api/" + Path.GetFileName(file))),
    ];

    [Theory]
    [MemberData(nameof(Recorded))]
    public void EveryRecordedFixtureReadsAsExpected(string fixture)
    {
        ProviderContextRead read = new GitHubAdapter().ReadContext(FakeEnvironment.Fixture("github", fixture));

        Assert.Empty(read.Diagnostics);
        Assert.Equal(File.ReadAllText(FakeEnvironment.File("github", fixture, "expected.json")), Serialize(read.Context));
    }

    [Theory]
    [MemberData(nameof(ScrubbedFiles))]
    public void TheFixturesAreScrubbed(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        string text = File.ReadAllText(RepositoryPaths.Combine("samples", "providers", "github", file));

        AssertNoSecretsOrEmails(text);
        using JsonDocument json = JsonDocument.Parse(text);
        AssertScrubbed(json.RootElement, file.StartsWith("pr-copilot/", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(Recorded))]
    public void TheEnvironmentsAreScrubbed(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture("github", fixture);

        AssertNoSecretsOrEmails(string.Join('\n', env.Variables.Select(v => v.Key + "=" + v.Value)));
        Assert.Equal("xping-fixtures/context-fixtures", env.GetVariable("GITHUB_REPOSITORY"));
        Assert.Equal(("3", "4"), (env.GetVariable("GITHUB_REPOSITORY_OWNER_ID"), env.GetVariable("GITHUB_REPOSITORY_ID")));
        foreach (string actor in new[] { "GITHUB_ACTOR", "GITHUB_TRIGGERING_ACTOR" })
            Assert.Contains(env.GetVariable(actor), (IEnumerable<string?>)["maintainer", "contributor"]);
    }

    /// <summary>Rewrites every <c>expected.json</c>; review the diff by hand.</summary>
    [Fact(Explicit = true)]
    public void RegenerateRecordedContexts()
    {
        foreach (string fixture in FakeEnvironment.RecordedNames("github"))
        {
            ProviderContext context = new GitHubAdapter().ReadContext(FakeEnvironment.Fixture("github", fixture)).Context;
            File.WriteAllText(FakeEnvironment.File("github", fixture, "expected.json"), Serialize(context));
        }
    }

    private static string Serialize(ProviderContext context)
    {
        JsonObject json = JsonSerializer.SerializeToNode(context, Options)!.AsObject();

        // ProviderContextSource derives them; the reader doesn't (Spec 008 §3.1).
        json.Remove("capabilities");
        return json.ToJsonString(Options) + "\n";
    }

    private static void AssertNoSecretsOrEmails(string text)
    {
        Assert.DoesNotMatch(TokenShape(), text);
        Assert.All(Email().Matches(text), email => Assert.True(
            email.Value is "maintainer@example.com" or "contributor@example.com" or "GitHub@example.com"
                || email.Value.StartsWith("git@github.com", StringComparison.Ordinal),
            $"An email is left: {email.Value}"));
    }

    private static void AssertScrubbed(JsonElement element, bool copilotAllowed)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                    AssertScrubbed(item, copilotAllowed);
                break;

            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    if (property.Name.EndsWith("node_id", StringComparison.Ordinal))
                        Assert.Matches(NodeId(), property.Value.GetString());
                    AssertScrubbed(property.Value, copilotAllowed);
                }

                if (element.TryGetProperty("login", out JsonElement login) && element.TryGetProperty("id", out JsonElement id))
                    AssertAccount(login.GetString()!, id.GetInt64(), copilotAllowed);
                break;
        }
    }

    private static void AssertAccount(string login, long id, bool copilotAllowed)
    {
        if (Placeholders.TryGetValue(login, out long placeholder))
            Assert.Equal(placeholder, id);
        else if (copilotAllowed && login == "Copilot")
            Assert.Equal(198982749, id);
        else
            Assert.True(GitHubAccounts.TryGetValue(login, out long known) && known == id, $"An account is left: {login} ({id})");
    }

    [GeneratedRegex(@"(?:gh[pousr]_|github_pat_)[A-Za-z0-9]", RegexOptions.CultureInvariant)]
    private static partial Regex TokenShape();

    [GeneratedRegex(@"[A-Za-z0-9._+-]+@[A-Za-z0-9-]+\.[A-Za-z0-9.-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"^N_\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex NodeId();
}
