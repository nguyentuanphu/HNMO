// <copyright file="SessionFiles.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer.Archive;

using System.Globalization;
using System.IO;
using System.Text.Json;

/// <summary>The files of a session.</summary>
internal static class SessionFiles
{
    /// <summary>The name of the file with what is known about the session.</summary>
    public const string Metadata = "session.json";

    /// <summary>The smallest size of a packet.</summary>
    public const int MinimumPacketSize = 3;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Gets the name of a file with packets.</summary>
    /// <param name="index">The number of the file, from 0.</param>
    /// <returns>The name.</returns>
    public static string GetPartName(int index) => string.Create(CultureInfo.InvariantCulture, $"part-{index:D3}.mucap");

    /// <summary>Writes a time as part of a name.</summary>
    /// <param name="time">The time.</param>
    /// <returns>The text.</returns>
    public static string GetTimeText(DateTime time) => time.ToString("yyyy-MM-dd_HH-mm-ss", CultureInfo.InvariantCulture);

    /// <summary>Writes the first line of a file.</summary>
    /// <param name="time">The time at which the session started.</param>
    /// <returns>The line.</returns>
    public static string GetHeader(DateTime time) => time.ToString("O", CultureInfo.InvariantCulture);

    /// <summary>Opens a file with packets, also while it's written.</summary>
    /// <param name="session">The session.</param>
    /// <param name="part">The name of the file.</param>
    /// <returns>The reader; <c>null</c> if the file is gone.</returns>
    public static StreamReader? OpenPart(ArchivedSessionInfo session, string part)
    {
        var path = Path.Combine(session.DirectoryPath, Path.GetFileName(part));
        return File.Exists(path) ? new(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8) : null;
    }

    /// <summary>Reads a line with a packet.</summary>
    /// <param name="line">The line.</param>
    /// <returns>The time since the start, the direction and the packet; <c>null</c> if the line is broken.</returns>
    public static (TimeSpan Time, bool ToServer, byte[] Data)? ReadLine(string line)
        => line.Split(';') is { Length: >= 4 } fields
            && long.TryParse(fields[0], CultureInfo.InvariantCulture, out var ticks)
            && bool.TryParse(fields[1], out var toServer)
            && int.TryParse(fields[2], CultureInfo.InvariantCulture, out var size)
            && size >= MinimumPacketSize
            && fields[3].TryParseArray() is { } data
            && data.Length == size
            ? (TimeSpan.FromTicks(ticks), toServer, data)
            : null;

    /// <summary>Ends a session whose server crashed. The numbers come from the files, because the last ones weren't written.</summary>
    /// <param name="session">The session.</param>
    public static void EndInterrupted(ArchivedSessionInfo session)
    {
        var metadata = session.Metadata;
        var (count, size, last) = (0L, 0L, TimeSpan.Zero);
        foreach (var part in metadata.Parts)
        {
            using var reader = OpenPart(session, part);
            reader?.ReadLine();
            while (reader?.ReadLine() is { } line)
            {
                if (ReadLine(line) is { } packet)
                {
                    count++;
                    size += packet.Data.Length;
                    last = packet.Time > last && packet.Time < DateTime.MaxValue - metadata.StartTimestamp ? packet.Time : last;
                }
            }
        }

        (metadata.PacketCount, metadata.TotalBytes) = (count, size);
        (metadata.EndTimestamp, metadata.WasInterrupted) = (metadata.StartTimestamp + last, true);
        WriteMetadata(session.DirectoryPath, metadata);
    }

    /// <summary>Reads what is known about a session.</summary>
    /// <param name="directory">The folder.</param>
    /// <returns>The metadata; <c>null</c> if they are missing or broken.</returns>
    public static ArchivedSessionMetadata? ReadMetadata(string directory)
    {
        try
        {
            using var stream = new FileStream(Path.Combine(directory, Metadata), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize<ArchivedSessionMetadata>(stream, Options);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>Writes what is known about a session. Whoever reads meanwhile gets the old file or the new one.</summary>
    /// <param name="directory">The folder.</param>
    /// <param name="metadata">The metadata.</param>
    public static void WriteMetadata(string directory, ArchivedSessionMetadata metadata)
    {
        var path = Path.Combine(directory, Metadata);
        var newPath = path + ".new";
        File.WriteAllText(newPath, JsonSerializer.Serialize(metadata, Options));
        File.Move(newPath, path, true);
    }
}
