// <copyright file="UnixStatePathGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Shared Unix state-directory and secret-file safety checks (reject symlinks, reject relative or <c>/tmp</c>/<c>/var/tmp</c>
/// <c>$XDG_STATE_HOME</c> values, enforce <c>0700</c> on newly created directories, and verify secret files have no group/world bits).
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

        if (IsUnderForbiddenTempRoot(candidate.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) || IsUnderForbiddenTempRoot(full))
        {
            return false;
        }

        try
        {
            // On a fresh computer ~/.local/state isn't there yet, and asking for the link target of a missing directory is an error.
            // So every directory of the path is looked at, and only the links among them are followed.
            for (var part = full; !string.IsNullOrEmpty(part); part = Path.GetDirectoryName(part))
            {
                if (new FileInfo(part).LinkTarget is not null
                    && Directory.ResolveLinkTarget(part, returnFinalTarget: true)?.FullName is { } resolved
                    && IsUnderForbiddenTempRoot(resolved.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
                {
                    return false;
                }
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

    /// <summary>
    /// The machine-wide state directory of <paramref name="leafName"/> followed by the per-user one, in the order they are tried
    /// (Windows: <c>%ProgramData%</c>, then <c>%LocalAppData%</c>; elsewhere <paramref name="systemDir"/>, then the safe XDG/HOME directory).
    /// A program that may not write the first one keeps its state in the second.
    /// </summary>
    /// <param name="systemDir">Primary Unix system directory (e.g. <c>/var/lib/hnmo/licence-hw</c>).</param>
    /// <param name="leafName">Leaf directory name.</param>
    /// <returns>The directories, none of them created.</returns>
    public static IReadOnlyList<string> CandidateDirectories(string systemDir, string leafName)
    {
        if (OperatingSystem.IsWindows())
        {
            return new[] { Environment.SpecialFolder.CommonApplicationData, Environment.SpecialFolder.LocalApplicationData }
                .Select(Environment.GetFolderPath)
                .Where(root => !string.IsNullOrWhiteSpace(root))
                .Select(root => Path.Combine(root, "HNMO", leafName))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        var candidates = new List<string>(2);
        if (!IsSymlink(systemDir))
        {
            candidates.Add(systemDir);
        }

        if (ResolveSafeFallbackSubdir(leafName) is { } fallback && !candidates.Contains(fallback, StringComparer.Ordinal))
        {
            candidates.Add(fallback);
        }

        return candidates;
    }

    /// <summary>
    /// Writes <paramref name="content"/> beside <paramref name="filePath"/>, flushes it to the disk and renames it into place
    /// (mode <c>0600</c> on Unix), so a crash or a power cut leaves the old file or the new one, never half of one.
    /// </summary>
    /// <param name="filePath">The file; its directory is created (mode <c>0700</c>) when absent.</param>
    /// <param name="content">The content.</param>
    /// <param name="overwrite">Whether an existing file may be replaced.</param>
    /// <returns><see langword="true"/> when the file was written; <see langword="false"/> when it exists already or can't be written.</returns>
    public static bool TryWriteFile(string filePath, ReadOnlySpan<byte> content, bool overwrite)
    {
        var tmpPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        var moved = false;
        try
        {
            EnsureDirectory0700(Path.GetDirectoryName(filePath)!);
            var options = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None,
            };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = FileMode0600;
            }

            using (var stream = new FileStream(tmpPath, options))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            // On macOS and Linux a move that must not overwrite looks first and renames then: of several programs which start
            // together each could win. So they take turns.
            using (overwrite ? null : SharedStateFile.Lock(filePath))
            {
                File.Move(tmpPath, filePath, overwrite);
            }

            moved = true;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            if (!moved)
            {
                TryDelete(tmpPath);
            }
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
    /// <param name="allowGroupRead">Whether the group may read it: systemd shows its access entry for the service's user as the group's.</param>
    /// <returns><see langword="true"/> when safe to trust; otherwise <see langword="false"/>.</returns>
    public static bool IsTrustedUnixSecretFile(string filePath, bool allowGroupRead = false)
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
                if ((mode & ForbiddenSecretBits & ~(allowGroupRead ? UnixFileMode.GroupRead : UnixFileMode.None)) != 0)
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

    /// <summary>
    /// Takes the group and world permissions off a secret file of this program (a copied or restored folder often has them),
    /// then verifies it like <see cref="IsTrustedUnixSecretFile"/>.
    /// </summary>
    /// <param name="filePath">Path to the existing secret or key file.</param>
    /// <returns><see langword="true"/> when safe to use; otherwise <see langword="false"/>.</returns>
    public static bool TryRestrictSecretFile(string filePath)
    {
        if (IsTrustedUnixSecretFile(filePath))
        {
            return true;
        }

        if (OperatingSystem.IsWindows() || IsSymlink(filePath))
        {
            return false;
        }

        try
        {
            File.SetUnixFileMode(filePath, FileMode0600);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        return IsTrustedUnixSecretFile(filePath);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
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
