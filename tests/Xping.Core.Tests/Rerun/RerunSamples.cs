// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xping.Core.Rerun;
using Xping.Testing;

namespace Xping.Core.Tests.Rerun;

/// <summary>The fixtures of Spec 081 §12 (<c>samples/rerun/</c>).</summary>
internal static class RerunSamples
{
    private const string RequestSuffix = ".request.json";

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        NewLine = "\n",
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
    };

    private static string Folder { get; } = RepositoryPaths.Combine("samples", "rerun");

    public static IEnumerable<string> Cases() => Directory.EnumerateFiles(Folder, "*" + RequestSuffix)
        .Select(f => Path.GetFileName(f)[..^RequestSuffix.Length])
        .Order(StringComparer.Ordinal);

    public static RerunRequest Request(string name)
    {
        RequestFile file = JsonSerializer.Deserialize<RequestFile>(
            File.ReadAllText(Path.Combine(Folder, name + RequestSuffix)), Options)!;
        return new RerunRequest(
            file.Command,
            file.Tests,
            file.ResultsDirectory,
            file.WorkingDirectory ?? "",
            file.DotnetMode ?? DotnetTestModes.FromGlobalJson(file.GlobalJson),
            file.Template);
    }

    public static string PlanFile(string name) => Path.Combine(Folder, name + ".plan.json");

    public static string Json(RerunPlan plan) => JsonSerializer.Serialize(plan, Options) + "\n";

#pragma warning disable CA1812 // Instantiated by JsonSerializer.
    private sealed record RequestFile(
        IReadOnlyList<string> Command,
        IReadOnlyList<RerunTest> Tests,
        string ResultsDirectory,
        string? WorkingDirectory = null,
        DotnetTestMode? DotnetMode = null,
        string? GlobalJson = null,
        string? Template = null);
#pragma warning restore CA1812
}
