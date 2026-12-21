// <copyright file="FolderSeatStatus.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The folder limit as this program sees it now (<see cref="FolderSeat.Status"/>).</summary>
/// <param name="Enforced">Whether the HNMO developer's hub has the folder limit switched on for this folder.</param>
/// <param name="HasSeat">Whether this folder holds a seat (always <c>true</c> while the limit is off).</param>
/// <param name="Allowed">The folders allowed at once on this computer.</param>
/// <param name="MachineId">This computer's id.</param>
/// <param name="OtherHolders">The paths of the other folders which hold a seat.</param>
public sealed record FolderSeatStatus(bool Enforced, bool HasSeat, int Allowed, string MachineId, IReadOnlyList<string> OtherHolders)
{
    /// <summary>Gets the status while the folder limit is off.</summary>
    public static FolderSeatStatus Off { get; } = new(false, true, 0, string.Empty, []);

    /// <summary>Gets a value indicating whether no player may log in to this folder now.</summary>
    public bool IsBlocked => this.Enforced && !this.HasSeat;

    /// <summary>
    /// Returns just the folder or file name of <paramref name="entry"/> without parent directories, handling both
    /// <c>/</c> and <c>\</c> separators cross-platform while preserving non-path sentinels.
    /// </summary>
    /// <param name="entry">A folder path, file path, folder code, or sentinel string.</param>
    /// <returns>The display name without parent directory segments, or <c>"?"</c> when empty.</returns>
    public static string DisplayNameOf(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return "?";
        }

        var trimmed = entry.Trim().TrimEnd('/', '\\');
        if (trimmed.Length == 0 || (trimmed.Length == 2 && char.IsAsciiLetter(trimmed[0]) && trimmed[1] == ':'))
        {
            return "?";
        }

        var lastSeparator = trimmed.LastIndexOfAny(['/', '\\']);
        var name = lastSeparator >= 0 ? trimmed[(lastSeparator + 1)..] : trimmed;
        return name.Length == 0 ? "?" : name;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="entry"/> contains a path separator (<c>/</c> or <c>\</c>).
    /// </summary>
    /// <param name="entry">The value to inspect.</param>
    /// <returns><see langword="true"/> if <paramref name="entry"/> looks like a path with directory segments.</returns>
    public static bool LooksLikeFullPath(string? entry) =>
        !string.IsNullOrEmpty(entry) && (entry.Contains('/') || entry.Contains('\\'));

    /// <summary>
    /// Replaces known full filesystem paths (and their parent directories, handling both <c>/</c> and <c>\</c>
    /// separators case-insensitively) inside <paramref name="message"/> so remote UI messages never leak host
    /// directory structures.
    /// </summary>
    /// <param name="message">The raw exception or diagnostic message.</param>
    /// <param name="fullPaths">Candidate file or directory paths that may appear inside <paramref name="message"/>.</param>
    /// <returns>The scrubbed message with full paths replaced by their display names and parent prefixes removed.</returns>
    public static string ScrubPaths(string? message, params string?[] fullPaths)
    {
        if (string.IsNullOrEmpty(message) || fullPaths.Length == 0)
        {
            return message ?? string.Empty;
        }

        var result = message;
        foreach (var raw in fullPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            var trimmed = raw.Trim().TrimEnd('/', '\\');
            if (!LooksLikeFullPath(trimmed))
            {
                continue;
            }

            var display = DisplayNameOf(trimmed);
            var backslashVariant = trimmed.Replace('/', '\\');
            var slashVariant = trimmed.Replace('\\', '/');
            foreach (var variant in new[] { trimmed, backslashVariant, slashVariant }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                result = result.Replace(variant, display, StringComparison.OrdinalIgnoreCase);
            }

            var lastSeparator = trimmed.LastIndexOfAny(['/', '\\']);
            if (lastSeparator <= 0)
            {
                continue;
            }

            var parent = trimmed[..lastSeparator];
            if (!LooksLikeFullPath(parent))
            {
                continue;
            }

            var parentBack = parent.Replace('/', '\\');
            var parentSlash = parent.Replace('\\', '/');
            foreach (var parentWithSep in new[] { parent + "\\", parent + "/", parentBack + "\\", parentSlash + "/" }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                result = result.Replace(parentWithSep, string.Empty, StringComparison.OrdinalIgnoreCase);
            }

            foreach (var parentOnly in new[] { parent, parentBack, parentSlash }.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                result = result.Replace(parentOnly, "?", StringComparison.OrdinalIgnoreCase);
            }
        }

        return result;
    }
}
