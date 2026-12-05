// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;
using Xping.Cli.Fingerprints;
using Xping.Core.Git;

namespace Xping.Cli.Commands;

/// <summary><c>xping fingerprint add</c>: give every test without one a stable fingerprint (Spec 042).</summary>
internal static class FingerprintCommand
{
    public static Command Create(CliContext context)
    {
        var paths = new Argument<string[]>("paths")
        {
            Description = "Files or directories to mark, relative to the current directory. Default: the whole repository.",
            Arity = ArgumentArity.ZeroOrMore,
        };

        // §3: each path must exist; whether it lies inside the repository is checked once git has found it.
        paths.Validators.Add(result =>
        {
            foreach (string path in result.Tokens.Select(t => t.Value))
            {
                if (!Exists(context.Workspace.CurrentDirectory, path))
                    result.AddError($"No such file or directory: {path}");
            }
        });

        var attribute = new Option<bool>("--attribute")
        {
            Description = "Add a TestFingerprintAttribute class to each test project that has none, then write [TestFingerprint(\"…\")] markers.",
        };
        var dryRun = CommonOptions.DryRun();
        var check = new Option<bool>("--check")
        {
            Description = "Write nothing; list tests without a fingerprint and fingerprints on more than one test, and exit 3 when there are any.",
        };

        var add = new Command("add", "Add a fingerprint to every test that has none: [TestFingerprint(\"…\")] where it compiles, else a // xping:fp comment.")
        {
            paths, attribute, dryRun, check,
        };
        add.Validators.Add(result =>
        {
            if (result.GetValue(check) && (result.GetValue(attribute) || result.GetValue(dryRun)))
                result.AddError("--check can't be combined with --attribute or --dry-run.");
        });

        add.SetAction((parseResult, cancellationToken) =>
        {
            // TODO(spec 042 phase 3): --check (§8, §9.2).
            if (parseResult.GetValue(check))
                return Task.FromResult(NotImplemented.Report(context, "fingerprint add --check"));

            FingerprintAddRequest request = new(
                parseResult.GetValue(paths) ?? [], parseResult.GetValue(attribute), parseResult.GetValue(dryRun));
            return new FingerprintAddPipeline(context, new GitRunner()).RunAsync(request, cancellationToken);
        });

        return new Command("fingerprint", "Manage stable test fingerprints.") { add };
    }

    private static bool Exists(string currentDirectory, string path)
    {
        try
        {
            string full = Path.GetFullPath(path, currentDirectory);
            return File.Exists(full) || Directory.Exists(full);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
