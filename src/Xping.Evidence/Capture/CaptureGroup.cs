// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Sessions;

namespace Xping.Evidence.Capture;

/// <summary>One <c>capture</c> call's folder (Spec 080 §5.1).</summary>
/// <param name="Directory">Its full path.</param>
/// <param name="Summary">What its summary says.</param>
/// <param name="SessionFiles">Its session files' full paths, ordinal. None: the group is empty.</param>
public sealed record CaptureGroup(string Directory, CaptureSummaryHead Summary, IReadOnlyList<string> SessionFiles)
{
    /// <summary>Gets whether it holds no session: never selected, never read (§6.1).</summary>
    public bool IsEmpty => SessionFiles.Count == 0;
}

/// <summary>Groups to read together, and how.</summary>
/// <param name="Folder">The capture folder they were selected from; null for a group read whole.</param>
/// <param name="Mode">How they were selected.</param>
/// <param name="Groups">The groups, in path order.</param>
/// <param name="NotSelected">CI: how many groups were left out, per reason, for XPD034.</param>
public sealed record CaptureSelection(
    string? Folder,
    CaptureSelectionMode Mode,
    IReadOnlyList<CaptureGroup> Groups,
    IReadOnlyDictionary<SessionSkipReason, int> NotSelected);

/// <summary>How groups were selected, which says what of them gives way to another group.</summary>
public enum CaptureSelectionMode
{
    /// <summary>A named or walked group, read as it is.</summary>
    Whole,

    /// <summary>CI: this run's groups. A later run attempt replaces an earlier one's projects (§6.2).</summary>
    ThisRun,

    /// <summary>The latest chain by time. A newer group's first run replaces an older one's tests (§6.2).</summary>
    Latest,
}
