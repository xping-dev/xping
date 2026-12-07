// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.History.Tests.Size;

// Usage: dotnet run -c Release -- <full|small> <root>
// Builds <root>/history.git (branch xping-history, one commit per run, a compaction a day, repacked)
// and writes Spec 006 §12's report to <root>/report.md. The root is kept.
if (args.Length != 2 || args[0] is not ("full" or "small"))
{
    await Console.Error.WriteLineAsync("usage: HistoryGen <full|small> <root>");
    return 64;
}

HistorySizeScenario scenario = args[0] == "full" ? HistorySizeScenario.Full : HistorySizeScenario.Small;
string root = Path.GetFullPath(args[1]);
if (Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any())
{
    await Console.Error.WriteLineAsync($"{root} is not empty");
    return 1;
}

HistorySizeReport report = await HistorySizeGenerator.RunAsync(scenario, root, CancellationToken.None);
string markdown = report.ToMarkdown();
await File.WriteAllTextAsync(Path.Combine(root, "report.md"), markdown);
await Console.Out.WriteLineAsync(markdown);
return 0;
