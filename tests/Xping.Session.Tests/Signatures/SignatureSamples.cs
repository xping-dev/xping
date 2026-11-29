// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;
using Xping.Session.Signatures;
using Xping.Testing;

namespace Xping.Session.Tests.Signatures;

/// <summary>One failure from <c>samples/signatures</c>, with the extra inputs a fixture may name.</summary>
internal sealed record SignatureInput(
    TestOutcome Outcome,
    string? ExceptionType,
    string? Message,
    string? StackTrace,
    FailureSite? Site,
    string? RepositoryRoot)
{
    public SignatureComputation Compute() =>
        FailureSignatureBuilder.Compute(Outcome, ExceptionType, Message, StackTrace, Site, RepositoryRoot);

    public FailureSignature? Sign() => Compute().Signature;
}

/// <summary>What a fixture says the builder must produce.</summary>
internal sealed record SignatureExpectation(SignatureDialect Dialect, string Hash, SignatureQuality Quality, IReadOnlyList<string> Frames);

/// <summary>One golden case: <c>samples/signatures/&lt;dialect&gt;/&lt;case&gt;.json</c>.</summary>
internal sealed record SignatureCase(string Name, SignatureInput Input, SignatureExpectation? Expected)
{
    public override string ToString() => Name;
}

/// <summary>Reads the signature fixtures (Spec 001 §9).</summary>
internal static class SignatureSamples
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "signatures");

    private static readonly JsonSerializerOptions Options = XpingSerializerOptions.FileOptions;

    public static IReadOnlyList<SignatureCase> Cases() =>
    [
        .. System.IO.Directory.EnumerateDirectories(Directory)
            .SelectMany(d => System.IO.Directory.EnumerateFiles(d, "*.json"))
            .OrderBy(p => p, StringComparer.Ordinal)
            .Select(Read),
    ];

    public static IEnumerable<SignatureCase> In(string dialect) =>
        Cases().Where(c => c.Name.StartsWith(dialect + "/", StringComparison.Ordinal));

    public static (IReadOnlyList<(string Name, SignatureInput A, SignatureInput B)> Equal,
        IReadOnlyList<(string Name, SignatureInput A, SignatureInput B)> Different) Pairs()
    {
        JsonNode root = JsonNode.Parse(File.ReadAllText(Path.Combine(Directory, "pairs.json")))!;

        static List<(string, SignatureInput, SignatureInput)> List(JsonNode node) =>
        [
            .. node.AsArray().Select(p => (
                p!["name"]!.GetValue<string>(),
                Input(p["a"]!),
                Input(p["b"]!))),
        ];

        return (List(root["equal"]!), List(root["different"]!));
    }

    private static SignatureCase Read(string path)
    {
        JsonNode root = JsonNode.Parse(File.ReadAllText(path))!;
        string name = Path.GetRelativePath(Directory, path).Replace('\\', '/')[..^".json".Length];

        JsonNode? expected = root["expected"];
        return new SignatureCase(
            name,
            Input(root["input"]!),
            expected is null
                ? null
                : new SignatureExpectation(
                    expected["dialect"].Deserialize<SignatureDialect>(Options),
                    expected["hash"]!.GetValue<string>(),
                    expected["quality"].Deserialize<SignatureQuality>(Options),
                    [.. expected["frames"]!.AsArray().Select(f => f!.GetValue<string>())]));
    }

    private static SignatureInput Input(JsonNode node) => new(
        node["outcome"].Deserialize<TestOutcome>(Options),
        node["exceptionType"]?.GetValue<string>(),
        node["message"]?.GetValue<string>(),
        node["stackTrace"]?.GetValue<string>(),
        node["site"] is { } site ? site.Deserialize<FailureSite>(Options) : null,
        node["repositoryRoot"]?.GetValue<string>());
}
