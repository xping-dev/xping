// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>One weakening found on one pair of sides (Spec 086 §2).</summary>
/// <param name="Kind">The evidence kind (§9.2).</param>
/// <param name="File">The path the finding is on.</param>
/// <param name="Path">The anchor's path on its side.</param>
/// <param name="HeadPath">The file's head path, for a base anchor in a renamed file; null otherwise.</param>
/// <param name="Side">The anchor's side.</param>
/// <param name="Line">The anchor's line; null when only the file is known.</param>
/// <param name="Text">The anchor line as written; empty without a line.</param>
/// <param name="Message">What happened, without the full stop (§9.3).</param>
/// <param name="Data">The kind's own evidence data.</param>
internal sealed record WeakeningSignal(
    string Kind,
    string File,
    string Path,
    string? HeadPath,
    LocationSide Side,
    int? Line,
    string Text,
    string Message,
    IReadOnlyList<(string Key, EvidenceValue Value)> Data)
{
    /// <summary>A signal at a line of one side.</summary>
    /// <param name="kind">The evidence kind.</param>
    /// <param name="file">The path the finding is on.</param>
    /// <param name="renamedTo">The head path of a renamed file; null otherwise.</param>
    /// <param name="path">The anchor's path on its side.</param>
    /// <param name="side">The anchor's side.</param>
    /// <param name="lines">That side's lines.</param>
    /// <param name="line">The anchor's line; null, or one the side doesn't have, when only the file is known.</param>
    /// <param name="message">What happened, without the full stop.</param>
    /// <param name="data">The kind's own evidence data.</param>
    public static WeakeningSignal At(
        string kind,
        string file,
        string? renamedTo,
        string path,
        LocationSide side,
        IReadOnlyList<string> lines,
        int? line,
        string message,
        IEnumerable<(string Key, EvidenceValue Value)> data)
    {
        ArgumentNullException.ThrowIfNull(lines);
        int? known = line >= 1 && line <= lines.Count ? line : null;
        return new WeakeningSignal(
            kind,
            file,
            path,
            side == LocationSide.Base ? renamedTo : null,
            side,
            known,
            known is { } at ? lines[at - 1] : string.Empty,
            message,
            [.. data]);
    }
}
