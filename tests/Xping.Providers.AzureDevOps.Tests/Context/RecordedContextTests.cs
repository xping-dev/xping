// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Xping.Testing;
using Xping.Testing.Providers;

namespace Xping.Providers.AzureDevOps.Tests.Context;

/// <summary>The reader over what Azure Pipelines really sets: the fixtures recorded by Spec 048 §3.</summary>
public sealed partial class RecordedContextTests
{
    private const string Provider = "azure-devops";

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
        ProviderContextRead read = new AzureDevOpsAdapter().ReadContext(FakeEnvironment.Fixture(Provider, fixture));

        Assert.Empty(read.Diagnostics);
        Assert.Equal(File.ReadAllText(FakeEnvironment.File(Provider, fixture, "expected.json")), Serialize(read.Context));
    }

    [Theory]
    [MemberData(nameof(ScrubbedFiles))]
    public void TheFixturesAreScrubbed(string file)
    {
        string text = File.ReadAllText(RepositoryPaths.Combine("samples", "providers", Provider, file));

        Assert.DoesNotMatch(TokenShape(), text);
        Assert.DoesNotContain("SYSTEM_ACCESSTOKEN=", text, StringComparison.Ordinal);
        Assert.All(AnyGuid().Matches(text), guid => Assert.Matches(PlaceholderGuid(), guid.Value));
        Assert.All(Email().Matches(text), email => Assert.True(
            email.Value.EndsWith("@example.com", StringComparison.Ordinal) || email.Value is "xping-fixtures@dev.azure.com" or "git@ssh.dev.azure.com",
            $"An email is left: {email.Value}"));
        Assert.All(Organization().Matches(text), url => Assert.Equal("xping-fixtures", url.Groups["name"].Value));
        Assert.All(GitHubOwner().Matches(text), url => Assert.Equal("fixtures-owner", url.Groups["name"].Value));
    }

    [Theory]
    [MemberData(nameof(Recorded))]
    public void TheEnvironmentsHoldOnlyPlaceholderNames(string fixture)
    {
        FakeEnvironment env = FakeEnvironment.Fixture(Provider, fixture);

        Assert.Contains(env.GetVariable("SYSTEM_TEAMPROJECT"), (IEnumerable<string?>)["ContextFixtures", "OpsFixtures"]);
        Assert.Contains(env.GetVariable("BUILD_REPOSITORY_NAME"), (IEnumerable<string?>)["context-fixtures", "fixtures-owner/context-fixtures-gh"]);
        Assert.Contains(
            env.GetVariable("BUILD_REQUESTEDFOR"),
            (IEnumerable<string?>)["maintainer", "contributor", "Microsoft.VisualStudio.Services.TFS"]);
        Assert.Contains(env.GetVariable("BUILD_SOURCEVERSIONAUTHOR"), (IEnumerable<string?>)["maintainer", "contributor"]);
    }

    /// <summary>Rewrites every <c>expected.json</c>; review the diff by hand.</summary>
    [Fact(Explicit = true)]
    public void RegenerateRecordedContexts()
    {
        foreach (string fixture in FakeEnvironment.RecordedNames(Provider))
        {
            ProviderContext context = new AzureDevOpsAdapter().ReadContext(FakeEnvironment.Fixture(Provider, fixture)).Context;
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

    // Base64 JSON: a token's segments, or the context in a sign-in redirect.
    [GeneratedRegex("eyJ[A-Za-z0-9_-]{8,}", RegexOptions.CultureInvariant)]
    private static partial Regex TokenShape();

    [GeneratedRegex("[0-9A-Fa-f]{8}(?:-[0-9A-Fa-f]{4}){3}-[0-9A-Fa-f]{12}", RegexOptions.CultureInvariant)]
    private static partial Regex AnyGuid();

    [GeneratedRegex("^00000000-0000-0000-0000-[0-9]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderGuid();

    [GeneratedRegex(@"[A-Za-z0-9._+-]+@[A-Za-z0-9-]+\.[A-Za-z0-9.-]*[A-Za-z0-9]", RegexOptions.CultureInvariant)]
    private static partial Regex Email();

    [GeneratedRegex(@"//(?:[^/@\s""]+@)?(?:vssps\.)?dev\.azure\.com/(?<name>[A-Za-z0-9-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Organization();

    [GeneratedRegex(@"//github\.com/(?<name>[A-Za-z0-9-]+)", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubOwner();
}
