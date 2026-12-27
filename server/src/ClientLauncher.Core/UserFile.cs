// <copyright file="UserFile.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;

/// <summary>What was found when a per-user file was read.</summary>
public enum UserFileState
{
    /// <summary>The file does not exist.</summary>
    Missing,

    /// <summary>The file was read.</summary>
    Read,

    /// <summary>The file exists, but its content can't be used (not JSON, or far too large).</summary>
    Damaged,

    /// <summary>The file exists, but can't be opened right now (locked or no permission).</summary>
    Unavailable,
}

/// <summary>
/// Reads and writes the launcher's per-user files so that a player's data is never lost: a write replaces the whole
/// file or nothing, and a file which could not be read is copied aside before it is replaced.
/// </summary>
public static class UserFile
{
    /// <summary>Largest per-user JSON file which is read.</summary>
    public const int MaxJsonBytes = 8 * 1024 * 1024;

    private const int Attempts = 6;

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private static readonly ConcurrentDictionary<string, object> Locks = new(PathComparer);

    /// <summary>Files which could not be read, with the reason.</summary>
    private static readonly ConcurrentDictionary<string, UserFileState> NotRead = new(PathComparer);

    /// <summary>Returns the full path, or null when it is relative or can't be a path.</summary>
    /// <param name="path">The path as given.</param>
    /// <returns>The full path or null.</returns>
    public static string? TryNormalizePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Any(char.IsControl))
        {
            return null;
        }

        var trimmed = path.Trim();
        if (!Path.IsPathFullyQualified(trimmed))
        {
            return null;
        }

        try
        {
            return Path.GetFullPath(trimmed);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    /// <summary>Gets the lock which serializes read-change-write of one file within this process.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The lock object.</returns>
    public static object LockFor(string path) => Locks.GetOrAdd(Path.GetFullPath(path), static _ => new object());

    /// <summary>Reads a whole file, trying again for a moment while another program holds it.</summary>
    /// <param name="path">The file.</param>
    /// <param name="maxBytes">The largest size to accept.</param>
    /// <returns>The content.</returns>
    /// <exception cref="InvalidDataException">The file is larger than <paramref name="maxBytes"/>.</exception>
    public static byte[] ReadAllBytes(string path, int maxBytes) => Retry(() =>
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > maxBytes)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is too large.");
        }

        var content = new byte[stream.Length];
        var read = stream.ReadAtLeast(content, content.Length, throwOnEndOfStream: false);
        return read == content.Length ? content : content[..read];
    });

    /// <summary>Replaces a file in one step: readers see the old or the new content, never a part.</summary>
    /// <param name="path">The file.</param>
    /// <param name="content">The new content.</param>
    /// <param name="overwrite">False to keep a file which already exists.</param>
    /// <returns>True if the file was written, false if it existed and <paramref name="overwrite"/> is false.</returns>
    public static bool WriteAtomically(string path, ReadOnlySpan<byte> content, bool overwrite = true)
    {
        var target = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(target) ?? throw new IOException("The file has no folder.");
        Directory.CreateDirectory(directory);
        if (overwrite && File.Exists(target) && (File.GetAttributes(target) & FileAttributes.ReadOnly) != 0)
        {
            // A rename would replace it on some systems; read-only is the player's choice.
            throw new UnauthorizedAccessException($"{Path.GetFileName(target)} is read-only.");
        }

        var temp = Path.Combine(directory, $".{Path.GetFileName(target)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }

            return Retry(() =>
            {
                if (!overwrite && File.Exists(target))
                {
                    return false;
                }

                try
                {
                    File.Move(temp, target, overwrite);
                    return true;
                }
                catch (IOException) when (!overwrite && File.Exists(target))
                {
                    return false;
                }
            });
        }
        finally
        {
            TryDelete(temp);
        }
    }

    /// <summary>Copies a file to <c>&lt;name&gt;.&lt;time&gt;.bak</c> beside it.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The path of the copy.</returns>
    public static string CopyAside(string path) => Retry(() =>
    {
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture);
        var copy = $"{path}.{stamp}.bak";
        File.Copy(path, copy, overwrite: false);
        return copy;
    });

    /// <summary>
    /// Reads a JSON file. When the content can't be used, this is remembered, and the next
    /// <see cref="WriteJson{T}"/> copies the file aside before it replaces it.
    /// </summary>
    /// <typeparam name="T">The type of the content.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="options">The JSON options.</param>
    /// <param name="value">The content, or default.</param>
    /// <param name="onlyLook">True for a reader which never saves the file: nothing is remembered for the next write.</param>
    /// <returns>What was found.</returns>
    public static UserFileState ReadJson<T>(string path, JsonSerializerOptions? options, out T? value, bool onlyLook = false)
        where T : class
    {
        value = null;
        var target = Path.GetFullPath(path);
        if (!File.Exists(target))
        {
            if (!onlyLook)
            {
                NotRead.TryRemove(target, out _);
            }

            return UserFileState.Missing;
        }

        UserFileState state;
        try
        {
            ReadOnlySpan<byte> content = ReadAllBytes(target, MaxJsonBytes);
            if (content.StartsWith(Encoding.UTF8.Preamble))
            {
                content = content[Encoding.UTF8.Preamble.Length..];
            }

            value = JsonSerializer.Deserialize<T>(content, options);
            state = value is null ? UserFileState.Damaged : UserFileState.Read;
        }
        catch (Exception exception) when (exception is JsonException or InvalidDataException or NotSupportedException)
        {
            state = UserFileState.Damaged;
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            state = UserFileState.Missing;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            state = UserFileState.Unavailable;
        }

        if (onlyLook)
        {
            return state;
        }

        if (state is UserFileState.Damaged or UserFileState.Unavailable)
        {
            NotRead[target] = state;
        }
        else
        {
            NotRead.TryRemove(target, out _);
        }

        return state;
    }

    /// <summary>
    /// Reads a JSON file again which was busy when it was read before. Use it before saving, so that what the file
    /// holds is joined with the new content and not replaced by it.
    /// </summary>
    /// <typeparam name="T">The type of the content.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="options">The JSON options.</param>
    /// <param name="value">The content, or null.</param>
    /// <returns>True if the file was busy before and could be read now.</returns>
    public static bool TryReadMissedJson<T>(string path, JsonSerializerOptions? options, out T? value)
        where T : class
    {
        value = null;
        return NotRead.TryGetValue(Path.GetFullPath(path), out var state)
            && state == UserFileState.Unavailable
            && ReadJson(path, options, out value) == UserFileState.Read;
    }

    /// <summary>Writes a JSON file in one step, after keeping a copy of a file which could not be read before.</summary>
    /// <typeparam name="T">The type of the content.</typeparam>
    /// <param name="path">The file.</param>
    /// <param name="value">The content.</param>
    /// <param name="options">The JSON options.</param>
    public static void WriteJson<T>(string path, T value, JsonSerializerOptions? options)
    {
        var target = Path.GetFullPath(path);
        var content = JsonSerializer.SerializeToUtf8Bytes(value, options);
        lock (LockFor(target))
        {
            if (NotRead.ContainsKey(target) && File.Exists(target))
            {
                CopyAside(target);
            }

            WriteAtomically(target, content);
            NotRead.TryRemove(target, out _);
        }
    }

    private static T Retry<T>(Func<T> action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception exception) when (attempt < Attempts && IsPassing(exception))
            {
                Thread.Sleep(25 * attempt);
            }
        }
    }

    // A virus scanner or a second program may hold a file for a moment; Windows reports that as either of these.
    private static bool IsPassing(Exception exception) =>
        exception is UnauthorizedAccessException
        || (exception is IOException and not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Only a leftover temporary file.
        }
    }
}
