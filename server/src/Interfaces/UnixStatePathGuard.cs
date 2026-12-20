// <copyright file="UnixStatePathGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.IO;

/// <summary>
/// Shared Unix state-directory and secret-file safety checks (reject symlinks, reject relative or <c>/tmp</c>/<c>/var/tmp</c>
/// <c>$XDG_STATE_HOME</c> values, enforce <c>0700</c> on newly created directories, verify secret files have no group/world bits,
/// and probe writability before selecting <c>/var/lib/hnmo/*</c>).
/// </summary>
internal static class UnixStatePathGuard
{
    private const UnixFileMode DirMode0700 = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode FileMode0600 = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    private const UnixFileMode ForbiddenSecretBits =
        UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    /// <summary>Returns <see langword="true"/> when <paramref name="path"/> is a symbolic link (or cannot be inspected safely).</summary>
    /// <param name="path">File or directory path.</param>
    /// <returns><see langword="true"/> when <paramref name="path"/> is a symlink or inspection fails.</returns>
    public static bool IsSymlink(string path)
    {
        try
        {
            return new FileInfo(path).LinkTarget is not null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return true;
        }
    }

    /// <summary>Validates that an <c>$XDG_STATE_HOME</c> candidate is absolute and does not live or resolve under <c>/tmp</c> or <c>/var/tmp</c>.</summary>
    /// <param name="candidate">Candidate directory path.</param>
    /// <returns><see langword="true"/> when safe; otherwise <see langword="false"/>.</returns>
    public static bool IsSafeXdgStateHome(string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate) || candidate.Contains('\0', StringComparison.Ordinal) || !Path.IsPathRooted(candidate))
        {
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(candidate).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }

        if (IsUnderForbiddenTempRoot(full))
        {
            return false;
        }

        try
        {
            var resolved = Directory.ResolveLinkTarget(full, returnFinalTarget: true)?.FullName;
            if (resolved is not null && IsUnderForbiddenTempRoot(resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }

        return true;
    }

    /// <summary>Resolves a safe non-root state subdirectory (<c>$XDG_STATE_HOME/hnmo/&lt;leaf&gt;</c> or <c>~/.local/state/hnmo/&lt;leaf&gt;</c>), never under <c>/tmp</c> or <c>/var/tmp</c>.</summary>
    /// <param name="leafName">Leaf state directory name.</param>
    /// <returns>Safe absolute directory path, or <see langword="null"/> if none is safe.</returns>
    public static string? ResolveSafeFallbackSubdir(string leafName)
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_STATE_HOME");
        if (IsSafeXdgStateHome(xdg))
        {
            return Path.Combine(Path.GetFullPath(xdg!), "hnmo", leafName);
        }

        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(profile))
        {
            var homeState = Path.Combine(profile, ".local", "state");
            if (IsSafeXdgStateHome(homeState))
            {
                return Path.Combine(Path.GetFullPath(homeState), "hnmo", leafName);
            }
        }

        return null;
    }

    /// <summary>Resolves a Unix state directory for reading without creating directories or probing writes.</summary>
    /// <param name="systemDir">Primary system directory (e.g. <c>/var/lib/hnmo/licence-hw</c>).</param>
    /// <param name="leafName">Leaf directory name under safe fallback.</param>
    /// <param name="candidatePathInDir">Builds the target file path inside a candidate directory.</param>
    /// <returns>Directory path to inspect, or <see langword="null"/> if unavailable.</returns>
    public static string? ResolveStoreDirectoryForRead(string systemDir, string leafName, Func<string, string> candidatePathInDir)
    {
        if (!IsSymlink(systemDir) && Directory.Exists(systemDir))
        {
            var candidate = candidatePathInDir(systemDir);
            if (File.Exists(candidate) || IsSymlink(candidate))
            {
                return systemDir;
            }
        }

        return ResolveSafeFallbackSubdir(leafName);
    }

    /// <summary>Resolves a Unix state directory for writing by probing <paramref name="systemDir"/> before falling back to safe XDG/HOME.</summary>
    /// <param name="systemDir">Primary system directory.</param>
    /// <param name="leafName">Leaf directory name under safe fallback.</param>
    /// <returns>Writable directory path, or <see langword="null"/> if unavailable.</returns>
    public static string? ResolveStoreDirectoryForWrite(string systemDir, string leafName)
        => TryEnsureWritableDirectory(systemDir) ? systemDir : ResolveSafeFallbackSubdir(leafName);

    /// <summary>Ensures <paramref name="dir"/> exists, is not a symlink, gets mode <c>0700</c> if newly created on Unix, and accepts file creation.</summary>
    /// <param name="dir">Directory path.</param>
    /// <returns><see langword="true"/> when safe and writable; otherwise <see langword="false"/>.</returns>
    public static bool TryEnsureWritableDirectory(string dir)
    {
        if (string.IsNullOrWhiteSpace(dir))
        {
            return false;
        }

        try
        {
            EnsureDirectory0700(dir);
            var probePath = Path.Combine(dir, $".write-probe-{Guid.NewGuid():N}");
            try
            {
                if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
                {
                    var opts = new FileStreamOptions
                    {
                        Mode = FileMode.CreateNew,
                        Access = FileAccess.Write,
                        Share = FileShare.None,
                        UnixCreateMode = FileMode0600,
                    };
                    using var fs = new FileStream(probePath, opts);
                }
                else
                {
                    using var fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                }

                return true;
            }
            finally
            {
                try
                {
                    if (File.Exists(probePath))
                    {
                        File.Delete(probePath);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Creates <paramref name="dir"/> if absent, rejecting symlinks and applying mode <c>0700</c> when newly created on Unix.</summary>
    /// <param name="dir">Directory path.</param>
    public static void EnsureDirectory0700(string dir)
    {
        if (IsSymlink(dir))
        {
            throw new IOException("State directory must not be a symbolic link.");
        }

        var existed = Directory.Exists(dir);
        Directory.CreateDirectory(dir);
        if (!existed && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
        {
            File.SetUnixFileMode(dir, DirMode0700);
        }

        if (IsSymlink(dir))
        {
            throw new IOException("State directory must not be a symbolic link.");
        }
    }

    /// <summary>Verifies an existing secret/key file is not a symlink and has no group or world permission bits on Unix.</summary>
    /// <param name="filePath">Path to the existing secret or key file.</param>
    /// <returns><see langword="true"/> when safe to trust; otherwise <see langword="false"/>.</returns>
    public static bool IsTrustedUnixSecretFile(string filePath)
    {
        if (IsSymlink(filePath))
        {
            return false;
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            try
            {
                var mode = File.GetUnixFileMode(filePath);
                if ((mode & ForbiddenSecretBits) != 0)
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsUnderForbiddenTempRoot(string fullNormalized)
    {
        var cmp = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return string.Equals(fullNormalized, "/tmp", cmp)
            || fullNormalized.StartsWith("/tmp/", cmp)
            || string.Equals(fullNormalized, "/var/tmp", cmp)
            || fullNormalized.StartsWith("/var/tmp/", cmp);
    }
}
