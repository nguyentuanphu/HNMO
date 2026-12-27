// <copyright file="DiskSpaceHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;

/// <summary>
/// Resolves target directories (or nearest existing ancestor directories, following symlinks)
/// so <see cref="DriveInfo"/> inspects the actual mounted volume rather than root <c>/</c> on Linux.
/// </summary>
public static class DiskSpaceHelper
{
    /// <summary>
    /// Resolves <paramref name="path"/> to an existing directory (or its nearest existing ancestor,
    /// following symlinks/junctions) suitable for passing directly to <see cref="DriveInfo"/>.
    /// </summary>
    /// <param name="path">Target directory or file path (need not exist yet).</param>
    /// <returns>
    /// The resolved existing directory path, the path root if no ancestor exists, or <see langword="null"/>
    /// when <paramref name="path"/> is blank or invalid.
    /// </returns>
    public static string? ResolveDriveQueryDirectory(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }

        // UNC paths on Windows are unsupported by DriveInfo (ArgumentException); return immediately without probing SMB.
        if (full.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return full;
        }

        var current = TrimEndingSeparatorKeepingRoot(full);
        var visitedLinks = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var hops = 0;

        while (!string.IsNullOrEmpty(current) && hops++ < 64)
        {
            if (Directory.Exists(current))
            {
                return ResolveFinalExistingDirectory(current);
            }

            try
            {
                // Follow dangling symlinks so an ancestor on the link's target mount is checked instead of the link parent.
                var linkTarget = Directory.ResolveLinkTarget(current, returnFinalTarget: true);
                if (linkTarget is not null)
                {
                    var targetPath = TrimEndingSeparatorKeepingRoot(Path.GetFullPath(linkTarget.FullName));
                    if (!string.IsNullOrEmpty(targetPath)
                        && !string.Equals(targetPath, current, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                        && visitedLinks.Add(targetPath))
                    {
                        current = targetPath;
                        continue;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
            }

            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || string.Equals(parent, current, StringComparison.Ordinal))
            {
                break;
            }

            current = TrimEndingSeparatorKeepingRoot(parent);
        }

        return Path.GetPathRoot(full) ?? full;
    }

    /// <summary>
    /// Resolves the mount/drive root path containing <paramref name="queryDirectory"/> without
    /// falling back to <c>/</c> for separate Linux mounts.
    /// </summary>
    /// <param name="queryDirectory">An existing directory path (typically returned by <see cref="ResolveDriveQueryDirectory"/>).</param>
    /// <returns>The drive or mount point root path, or <see langword="null"/> if <paramref name="queryDirectory"/> is blank.</returns>
    public static string? ResolveDriveRoot(string? queryDirectory)
    {
        if (string.IsNullOrWhiteSpace(queryDirectory))
        {
            return null;
        }

        string full;
        try
        {
            full = TrimEndingSeparatorKeepingRoot(Path.GetFullPath(queryDirectory));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return null;
        }

        if (OperatingSystem.IsWindows())
        {
            return Path.GetPathRoot(full) ?? full;
        }

        try
        {
            string? bestMount = null;
            foreach (var drive in DriveInfo.GetDrives())
            {
                var mount = TrimEndingSeparatorKeepingRoot(drive.RootDirectory.FullName);
                if (string.IsNullOrEmpty(mount))
                {
                    continue;
                }

                var isMatch = string.Equals(full, mount, StringComparison.Ordinal)
                    || string.Equals(mount, "/", StringComparison.Ordinal)
                    || full.StartsWith(mount + "/", StringComparison.Ordinal);
                if (isMatch && (bestMount is null || mount.Length > bestMount.Length))
                {
                    bestMount = mount;
                }
            }

            if (!string.IsNullOrEmpty(bestMount))
            {
                return bestMount;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }

        return Path.GetPathRoot(full) ?? full;
    }

    /// <summary>
    /// Reads the available free space in bytes for the filesystem backing <paramref name="path"/>
    /// (resolved via <see cref="ResolveDriveQueryDirectory"/> rather than <c>Path.GetPathRoot</c>).
    /// </summary>
    /// <param name="path">Target file or directory path (need not exist yet).</param>
    /// <param name="freeBytes">Receives non-negative available free bytes when <see langword="true"/>.</param>
    /// <param name="driveInfoProvider">Optional test override invoked with the resolved query directory.</param>
    /// <returns><see langword="true"/> when a ready filesystem with positive total size was inspected.</returns>
    public static bool TryGetAvailableFreeBytes(
        string? path,
        out long freeBytes,
        Func<string, (bool IsReady, long TotalBytes, long AvailableFreeBytes)>? driveInfoProvider = null)
    {
        var queryDir = ResolveDriveQueryDirectory(path);
        if (!string.IsNullOrEmpty(queryDir))
        {
            try
            {
                var (isReady, totalBytes, availableFreeBytes) = driveInfoProvider is not null
                    ? driveInfoProvider(queryDir)
                    : ReadDriveBytes(queryDir);
                if (isReady && totalBytes > 0)
                {
                    freeBytes = Math.Max(0L, availableFreeBytes);
                    return true;
                }
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
            {
            }
        }

        freeBytes = 0;
        return false;
    }

    private static (bool IsReady, long TotalBytes, long AvailableFreeBytes) ReadDriveBytes(string queryDir)
    {
        var drive = new DriveInfo(queryDir);
        return drive.IsReady
            ? (true, drive.TotalSize, drive.AvailableFreeSpace)
            : (false, 0L, 0L);
    }

    private static string ResolveFinalExistingDirectory(string existingDir, int depth = 0)
    {
        if (depth > 16)
        {
            return existingDir;
        }

        var normalized = TrimEndingSeparatorKeepingRoot(Path.GetFullPath(existingDir));
        var root = Path.GetPathRoot(normalized);
        if (string.IsNullOrEmpty(root) || normalized.Length <= root.Length)
        {
            return string.IsNullOrEmpty(root) ? existingDir : root;
        }

        var current = root;
        var trimmedRootLength = root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Length;
        var remainder = normalized[trimmedRootLength..];
        foreach (var segment in remainder.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, segment);
            try
            {
                if (Directory.ResolveLinkTarget(next, returnFinalTarget: true) is { } target && Directory.Exists(target.FullName))
                {
                    current = ResolveFinalExistingDirectory(target.FullName, depth + 1);
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
            }

            current = next;
        }

        return Directory.Exists(current) ? current : existingDir;
    }

    private static string TrimEndingSeparatorKeepingRoot(string path)
    {
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        return string.IsNullOrEmpty(trimmed) ? (Path.GetPathRoot(path) ?? path) : trimmed;
    }
}
