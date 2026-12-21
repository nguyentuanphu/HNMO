// <copyright file="FolderSeatStatus.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>The folder limit as this program sees it now (<see cref="FolderSeat.Status"/>).</summary>
/// <param name="Enforced">Whether the HNMO developer's hub has the folder limit switched on for this folder.</param>
/// <param name="HasSeat">Whether this folder holds a seat (always <c>true</c> while the limit is off).</param>
/// <param name="Allowed">The folders allowed at once on this computer.</param>
/// <param name="MachineId">This computer's id.</param>
/// <param name="OtherHolders">The paths of the other folders which hold a seat.</param>
public sealed record FolderSeatStatus(bool Enforced, bool HasSeat, int Allowed, string MachineId, IReadOnlyList<string> OtherHolders)
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private static readonly string[] MacPrivateRoots = ["/var/", "/tmp/", "/etc/"];

    private static readonly Regex WindowsDrivePathInText = new(
        @"(?<![A-Za-z0-9_:\\/.])[A-Za-z]:[\\/][^\s'""`<>|*?()\[\]]+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex UncBackslashPathInText = new(
        @"(?<![A-Za-z0-9_\\])\\\\[^\s'""`<>|*?()\[\]\\]+(?:\\[^\s'""`<>|*?()\[\]\\]+)*",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex UncSlashPathInText = new(
        @"(?<![A-Za-z0-9_:/])//[^\s'""`<>|*?()\[\]/\\]+(?:/[^\s'""`<>|*?()\[\]/\\]+)+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex DriveRelativeMultiSegmentInText = new(
        @"(?<![A-Za-z0-9_:\\/.])[A-Za-z]:(?![\\/])(?:[^\s'""`<>|*?()\[\]\\/]+[\\/])+[^\s'""`<>|*?()\[\]\\/]*",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex DriveRelativeFileInText = new(
        @"(?<![A-Za-z0-9_:\\/.])[A-Za-z]:[A-Za-z0-9_-][A-Za-z0-9._-]*\.[A-Za-z][A-Za-z0-9_-]*\b",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex DriveRelativeNamePattern = new(
        @"^(?:[A-Za-z0-9_-][A-Za-z0-9._-]*\.[A-Za-z][A-Za-z0-9_-]*|[A-Za-z_][A-Za-z0-9._-]+)$",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    private static readonly Regex UnixRootPathInText = new(
        @"(?<![A-Za-z0-9_:.])/(?:home|Users|var|tmp|opt|srv|root|etc|mnt|media|Volumes|Applications|private|usr)(?:/[^\s'""`<>|*?()\[\]]*)+",
        RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexTimeout);

    /// <summary>Gets the status while the folder limit is off.</summary>
    public static FolderSeatStatus Off { get; } = new(false, true, 0, string.Empty, []);

    /// <summary>Gets a value indicating whether no player may log in to this folder now.</summary>
    public bool IsBlocked => this.Enforced && !this.HasSeat;

    /// <summary>
    /// Returns just the folder or file name of <paramref name="entry"/> without parent directories, handling both
    /// <c>/</c> and <c>\</c> separators cross-platform while preserving non-path sentinels.
    /// </summary>
    /// <param name="entry">A folder path, file path, folder code, or sentinel string.</param>
    /// <returns>The display name without parent directory segments, or <c>"?"</c> when empty or a root/bare UNC.</returns>
    public static string DisplayNameOf(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return "?";
        }

        var trimmed = entry.Trim().TrimEnd('/', '\\');
        if (trimmed.Length == 0 || IsBareUnc(trimmed) || IsDriveRootOnly(trimmed))
        {
            return "?";
        }

        var lastSeparator = trimmed.LastIndexOfAny(['/', '\\']);
        var name = lastSeparator >= 0
            ? trimmed[(lastSeparator + 1)..]
            : IsDrivePrefixed(trimmed)
                ? trimmed[2..]
                : trimmed;
        return name.Length == 0 ? "?" : name;
    }

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="entry"/> contains a path separator (<c>/</c> or <c>\</c>)
    /// or a Windows drive prefix (for example <c>D:plan.hnmo</c>, <c>D:folder</c>, or <c>D:</c>).
    /// </summary>
    /// <param name="entry">The value to inspect.</param>
    /// <returns><see langword="true"/> if <paramref name="entry"/> looks like a path with directory or drive segments.</returns>
    public static bool LooksLikeFullPath(string? entry)
    {
        if (string.IsNullOrWhiteSpace(entry))
        {
            return false;
        }

        if (entry.Contains('/') || entry.Contains('\\'))
        {
            return true;
        }

        return IsDrivePrefixed(entry.Trim());
    }

    /// <summary>
    /// Replaces known full filesystem paths (normalized via <see cref="Path.GetFullPath(string)"/>, lexical <c>..</c>
    /// collapse, symlink targets, and macOS <c>/private/...</c> aliases), standalone parent paths, any remaining
    /// absolute/UNC/drive-relative paths in free-form text, and full parent-prefixed suffixes so remote UI messages
    /// never leak host directory structures.
    /// </summary>
    /// <param name="message">The raw exception or diagnostic message.</param>
    /// <param name="fullPaths">Candidate file or directory paths that may appear inside <paramref name="message"/>.</param>
    /// <returns>The scrubbed message with full paths replaced by their display names.</returns>
    public static string ScrubPaths(string? message, params string?[] fullPaths)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var exactCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parentPrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var driveRelativePrefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in fullPaths)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                continue;
            }

            foreach (var candidate in ExpandCandidates(raw))
            {
                if (!LooksLikeFullPath(candidate))
                {
                    continue;
                }

                if (IsBareUnc(candidate) || IsDriveRootOnly(candidate))
                {
                    parentPrefixes.Add(candidate);
                    continue;
                }

                exactCandidates.Add(candidate);
                if (IsDrivePrefixed(candidate) && candidate.IndexOfAny(['/', '\\']) < 0)
                {
                    driveRelativePrefixes.Add(candidate[..2]);
                    continue;
                }

                var lastSeparator = candidate.LastIndexOfAny(['/', '\\']);
                if (lastSeparator <= 0)
                {
                    continue;
                }

                var parent = candidate[..lastSeparator];
                if (IsDriveRootOnly(parent) || IsBareUnc(parent) || LooksLikeFullPath(parent))
                {
                    parentPrefixes.Add(parent);
                }
            }
        }

        // Pass 1: exact known paths (including spaces, '..', symlinks, and macOS /private/... aliases).
        var result = message;
        foreach (var candidate in exactCandidates.OrderByDescending(static p => p.Length))
        {
            var display = DisplayNameOf(candidate);
            foreach (var variant in SeparatorVariants(candidate))
            {
                result = result.Replace(variant, display, StringComparison.OrdinalIgnoreCase);
            }
        }

        // Pass 2: standalone known parent paths (including bare UNC and drive roots) with strict boundary checks.
        const string rightBoundary = @"(?=$|[\s'""`<>|*?()\[\],;:]|\.(?=$|\s|['""`]))";
        foreach (var parent in parentPrefixes.OrderByDescending(static p => p.Length))
        {
            if (IsDriveRootOnly(parent))
            {
                var drivePattern = $@"(?<![A-Za-z0-9_]){Regex.Escape(parent)}[\\/]?{rightBoundary}";
                result = ReplaceSafe(result, drivePattern, "?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                continue;
            }

            foreach (var variant in SeparatorVariants(parent))
            {
                var boundaryPattern = $@"(?<![A-Za-z0-9_\\/.]){Regex.Escape(variant)}{rightBoundary}";
                result = ReplaceSafe(result, boundaryPattern, "?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
        }

        // Pass 3: scrub any remaining absolute/UNC/drive-relative/OS-root paths BEFORE partial parent fallback
        // so nested parent directories (e.g. drive-rooted siblings or UNC share segments) never leak.
        result = ScrubAbsolutePathsInText(result);

        // Pass 4: fallback for remaining known parent prefixes (e.g. non-standard Unix roots): consume full child path.
        foreach (var parent in parentPrefixes.OrderByDescending(static p => p.Length))
        {
            foreach (var variant in SeparatorVariants(parent))
            {
                var childPattern = $@"(?<![A-Za-z0-9_\\/.]){Regex.Escape(variant)}[\\/]([^\s'""`<>|*?()\[\]]+)";
                result = ReplaceSafe(
                    result,
                    childPattern,
                    static match => ReplaceTrimmedSuffix(match.Groups[1].Value),
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            }
        }

        // Pass 5: fallback for known drive-relative prefixes with path-like suffixes (never strips d:123 / s:6 / v:1).
        foreach (var drivePrefix in driveRelativePrefixes)
        {
            var pattern = $@"(?<![A-Za-z0-9_]){Regex.Escape(drivePrefix)}([^\s\\/'""`:<>]*[\\/.][^\s'""`<>|*?()\[\]]*|[A-Za-z_][A-Za-z0-9._-]+)";
            result = ReplaceSafe(
                result,
                pattern,
                static match => ReplaceTrimmedSuffix(match.Groups[1].Value),
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        }

        return result;
    }

    /// <summary>
    /// Replaces unknown Windows drive, UNC (both <c>\\</c> and <c>//</c>), drive-relative, and rooted OS Unix paths
    /// found in free-form error text with their display names while leaving HTTP(S) URLs and relative labels intact.
    /// </summary>
    /// <param name="message">The free-form error message.</param>
    /// <returns>The scrubbed message.</returns>
    public static string ScrubAbsolutePathsInText(string? message)
    {
        if (string.IsNullOrEmpty(message))
        {
            return string.Empty;
        }

        var result = UncBackslashPathInText.Replace(message, ReplaceMatchedPath);
        result = UncSlashPathInText.Replace(result, match => IsInsideHttpUrl(result, match.Index) ? match.Value : ReplaceMatchedPath(match));
        result = WindowsDrivePathInText.Replace(result, ReplaceMatchedPath);
        result = DriveRelativeMultiSegmentInText.Replace(result, ReplaceMatchedPath);
        result = DriveRelativeFileInText.Replace(result, ReplaceMatchedPath);
        result = UnixRootPathInText.Replace(result, match => IsInsideHttpUrl(result, match.Index) ? match.Value : ReplaceMatchedPath(match));
        return result;
    }

    private static string ReplaceSafe(string input, string pattern, string replacement, RegexOptions options) =>
        Regex.Replace(input, pattern, replacement, options, RegexTimeout);

    private static string ReplaceSafe(string input, string pattern, MatchEvaluator evaluator, RegexOptions options) =>
        Regex.Replace(input, pattern, evaluator, options, RegexTimeout);

    private static string ReplaceTrimmedSuffix(string rawSuffix)
    {
        var trimmed = rawSuffix.TrimEnd('.', ',', ';', ':');
        var punctuation = rawSuffix[trimmed.Length..];
        return DisplayNameOf(trimmed) + punctuation;
    }

    private static string ReplaceMatchedPath(Match match) => ReplaceTrimmedSuffix(match.Value);

    private static bool IsInsideHttpUrl(string text, int index)
    {
        var tokenStart = index;
        while (tokenStart > 0 && !char.IsWhiteSpace(text[tokenStart - 1]) && text[tokenStart - 1] is not ('\'' or '"' or '`' or '(' or '[' or '<' or '='))
        {
            tokenStart--;
        }

        var prefix = text.AsSpan(tokenStart, index - tokenStart);
        return prefix.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || prefix.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsDrivePrefixed(string value)
    {
        if (value.Length < 2 || !char.IsAsciiLetter(value[0]) || value[1] != ':')
        {
            return false;
        }

        if (value.Length == 2)
        {
            return true;
        }

        if (value[2] == ':')
        {
            return false;
        }

        if (value[2] is '/' or '\\')
        {
            return true;
        }

        var rest = value[2..];
        return rest.IndexOfAny(['/', '\\']) >= 0 || DriveRelativeNamePattern.IsMatch(rest);
    }

    private static bool IsDriveRootOnly(string value) =>
        value.Length == 2 && char.IsAsciiLetter(value[0]) && value[1] == ':';

    private static bool IsBareUnc(string trimmed)
    {
        if (trimmed.Length <= 2)
        {
            return false;
        }

        var isUncPrefix = (trimmed[0] == '\\' && trimmed[1] == '\\') || (trimmed[0] == '/' && trimmed[1] == '/');
        return isUncPrefix && trimmed[2..].IndexOfAny(['/', '\\']) < 0;
    }

    private static bool IsWindowsStylePath(string value) =>
        IsDrivePrefixed(value) || value.StartsWith("\\\\", StringComparison.Ordinal);

    private static IEnumerable<string> SeparatorVariants(string candidate)
    {
        var backslashVariant = candidate.Replace('/', '\\');
        var slashVariant = candidate.Replace('\\', '/');
        return new[] { candidate, backslashVariant, slashVariant }.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> ExpandCandidates(string raw)
    {
        var expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void AddWithMacAliases(string value)
        {
            var trimmed = value.Trim().TrimEnd('/', '\\');
            if (trimmed.Length == 0)
            {
                return;
            }

            if (expanded.Add(trimmed) && trimmed[0] == '/')
            {
                if (trimmed.StartsWith("/private/", StringComparison.OrdinalIgnoreCase))
                {
                    var stripped = trimmed["/private".Length..];
                    if (MacPrivateRoots.Any(r => stripped.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
                    {
                        expanded.Add(stripped);
                    }
                }
                else if (MacPrivateRoots.Any(r => trimmed.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
                {
                    expanded.Add("/private" + trimmed);
                }
            }
        }

        var initial = raw.Trim().TrimEnd('/', '\\');
        if (initial.Length == 0)
        {
            return expanded;
        }

        AddWithMacAliases(initial);
        if (NormalizeLexical(initial) is { } lexical)
        {
            AddWithMacAliases(lexical);
        }

        if (OperatingSystem.IsWindows() || !IsWindowsStylePath(initial))
        {
            string? full = null;
            try
            {
                full = Path.GetFullPath(initial);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
            }

            if (!string.IsNullOrEmpty(full))
            {
                AddWithMacAliases(full);
                TryAddResolvedLinkTarget(full, AddWithMacAliases);
            }
        }

        return expanded;
    }

    private static void TryAddResolvedLinkTarget(string fullPath, Action<string> add)
    {
        try
        {
            if (File.Exists(fullPath) && new FileInfo(fullPath).ResolveLinkTarget(returnFinalTarget: true) is { } fileTarget)
            {
                add(fileTarget.FullName);
            }
            else if (Directory.Exists(fullPath) && new DirectoryInfo(fullPath).ResolveLinkTarget(returnFinalTarget: true) is { } dirTarget)
            {
                add(dirTarget.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
        }
    }

    private static string? NormalizeLexical(string path)
    {
        if (!path.Contains("..", StringComparison.Ordinal) && !path.Contains("./", StringComparison.Ordinal) && !path.Contains(".\\", StringComparison.Ordinal))
        {
            return null;
        }

        var isUnc = path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
        var isDriveRoot = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\';
        var isUnixRoot = !isUnc && path.StartsWith('/');
        var sep = isUnc || isDriveRoot || path.Contains('\\') ? '\\' : '/';

        string prefix;
        string rest;
        if (isUnc)
        {
            prefix = $"{sep}{sep}";
            rest = path[2..];
        }
        else if (isDriveRoot)
        {
            prefix = $"{path[..2]}{sep}";
            rest = path[3..];
        }
        else if (isUnixRoot)
        {
            prefix = "/";
            rest = path[1..];
        }
        else
        {
            return null;
        }

        var stack = new List<string>();
        var minDepth = isUnc ? 1 : 0;
        foreach (var part in rest.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".")
            {
                continue;
            }

            if (part == "..")
            {
                if (stack.Count > minDepth)
                {
                    stack.RemoveAt(stack.Count - 1);
                }

                continue;
            }

            stack.Add(part);
        }

        return prefix + string.Join(sep, stack);
    }
}
