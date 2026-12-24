// <copyright file="HostAgreementLog.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Interfaces;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>One acceptance of the host agreement.</summary>
/// <param name="Id">The id of the acceptance.</param>
/// <param name="AcceptedAtUtc">When it was accepted.</param>
/// <param name="Version">The version of the agreement.</param>
/// <param name="Language">The language that was shown.</param>
/// <param name="TextHash">The SHA-256 of the text that was shown.</param>
/// <param name="Via">Where it was accepted, see <see cref="HostAgreementVia"/>.</param>
/// <param name="AccountName">The login name of who accepted it.</param>
public sealed record HostAgreementAcceptance(Guid Id, DateTimeOffset AcceptedAtUtc, string Version, string Language, string TextHash, string Via, string AccountName)
{
    /// <summary>Makes an acceptance of the current text.</summary>
    /// <param name="language">The language that was shown.</param>
    /// <param name="via">Where it was accepted.</param>
    /// <param name="accountName">The login name.</param>
    /// <param name="acceptedAtUtc">When; now, if not given.</param>
    /// <returns>The acceptance.</returns>
    public static HostAgreementAcceptance OfCurrentText(string? language, string via, string accountName, DateTimeOffset? acceptedAtUtc = null)
    {
        var text = HostAgreement.Text(language);
        return new HostAgreementAcceptance(Guid.NewGuid(), (acceptedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(), HostAgreement.Version, text.Language, text.Hash, via, accountName);
    }
}

/// <summary>Where the host agreement was accepted.</summary>
public static class HostAgreementVia
{
    /// <summary>The first account, made with Google.</summary>
    public const string Google = "google";

    /// <summary>The first account, made with the form for a computer without internet.</summary>
    public const string Offline = "offline";

    /// <summary>The first account, made with the start script's command.</summary>
    public const string CommandLine = "command-line";

    /// <summary>The agreement page, for a server whose account existed already.</summary>
    public const string Update = "update";
}

/// <summary>
/// The evidence of who accepted the host agreement and when: <c>save/host-agreement.jsonl</c>, one JSON line for each
/// acceptance, shared by all seasons of the folder. Lines are only ever added; nothing in HNMO changes or removes one.
/// Writers take the lock of <see cref="SharedStateFile"/>; readers need none.
/// </summary>
public static class HostAgreementLog
{
    /// <summary>The file name in the save folder.</summary>
    public const string FileName = "host-agreement.jsonl";

    private static readonly ConcurrentDictionary<string, CachedAnswer> Answers = new(StringComparer.Ordinal);

    /// <summary>Gets the file in a save folder.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The path.</returns>
    public static string PathIn(string saveDirectory) => Path.Combine(Path.GetFullPath(saveDirectory), FileName);

    /// <summary>Adds an acceptance. It is on the disk when this returns.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="acceptance">The acceptance.</param>
    /// <param name="lockWait">How long to wait for another writer (tests).</param>
    /// <exception cref="IOException">It can't be written, or another program holds the file.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not write it.</exception>
    public static void Append(string saveDirectory, HostAgreementAcceptance acceptance, TimeSpan? lockWait = null)
    {
        ArgumentNullException.ThrowIfNull(acceptance);
        var line = new JsonObject
        {
            ["id"] = acceptance.Id.ToString("D"),
            ["acceptedAtUtc"] = acceptance.AcceptedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["version"] = acceptance.Version,
            ["language"] = acceptance.Language,
            ["textHash"] = acceptance.TextHash,
            ["via"] = acceptance.Via,
            ["accountName"] = acceptance.AccountName,
        }.ToJsonString();
        var file = PathIn(saveDirectory);
        using var fileLock = Lock(file, lockWait);
        AppendLines(file, [line]);
    }

    /// <summary>Reads all acceptances, oldest first; a damaged line is passed over.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The acceptances.</returns>
    /// <exception cref="IOException">The file exists but can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    public static IReadOnlyList<HostAgreementAcceptance> Read(string saveDirectory)
    {
        var file = PathIn(saveDirectory);
        return File.Exists(file) ? LinesOf(ReadBytes(file)).Select(Parse).OfType<HostAgreementAcceptance>().ToList() : [];
    }

    /// <summary>Gets the newest acceptance of the current agreement; a change another program made counts at once.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The acceptance, or <c>null</c> when nobody accepted the current text yet.</returns>
    public static HostAgreementAcceptance? FindCurrent(string saveDirectory)
    {
        var file = PathIn(saveDirectory);
        Answers.TryGetValue(file, out var cached);
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return null;
            }

            if (cached is not null && cached.Length == info.Length && cached.WriteTimeUtc == info.LastWriteTimeUtc && cached.Version == HostAgreement.Version)
            {
                return cached.Acceptance;
            }

            var found = Read(saveDirectory).LastOrDefault(a => a.Version == HostAgreement.Version && HostAgreement.IsCurrentHash(a.TextHash));
            Answers[file] = new CachedAnswer(info.Length, info.LastWriteTimeUtc, HostAgreement.Version, found);
            return found;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not readable for a moment (a backup, a virus scanner): what was read last still holds.
            return cached?.Acceptance;
        }
    }

    /// <summary>
    /// Brings the acceptances of a backup back: those missing here are added, those here stay. A restore never takes
    /// evidence away.
    /// </summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="backup">The file of the backup.</param>
    public static void AddMissing(string saveDirectory, byte[] backup)
    {
        ArgumentNullException.ThrowIfNull(backup);
        var file = PathIn(saveDirectory);
        using var fileLock = Lock(file, null);
        var known = Read(saveDirectory).Select(a => a.Id).ToHashSet();
        var missing = LinesOf(backup).Where(line => Parse(line) is { } acceptance && known.Add(acceptance.Id)).ToList();
        if (missing.Count > 0)
        {
            AppendLines(file, missing);
        }
    }

    private static IDisposable Lock(string file, TimeSpan? wait) =>
        SharedStateFile.Lock(file, wait) ?? throw new IOException($"'{file}' can't be written: another program holds it, or the folder can't be written.");

    private static void AppendLines(string file, IReadOnlyList<string> lines)
    {
        using var stream = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);
        var length = stream.Length;
        try
        {
            var text = new StringBuilder();
            if (length > 0)
            {
                stream.Seek(-1, SeekOrigin.End);
                if (stream.ReadByte() != '\n')
                {
                    // A line another program couldn't finish: the new one must not run into it.
                    text.Append('\n');
                }
            }

            foreach (var line in lines)
            {
                text.Append(line).Append('\n');
            }

            stream.Seek(0, SeekOrigin.End);
            stream.Write(Encoding.UTF8.GetBytes(text.ToString()));
            stream.Flush(flushToDisk: true);
        }
        catch (IOException)
        {
            // Full disk: no half line stays.
            stream.SetLength(length);
            throw;
        }
    }

    private static byte[] ReadBytes(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static string[] LinesOf(byte[] bytes) => Encoding.UTF8.GetString(bytes).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static HostAgreementAcceptance? Parse(string line)
    {
        try
        {
            return JsonNode.Parse(line) is JsonObject json
                && Guid.TryParse(Field("id"), out var id)
                && DateTimeOffset.TryParse(Field("acceptedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                && Field("version") is { } version
                && Field("language") is { } language
                && Field("textHash") is { } hash
                    ? new HostAgreementAcceptance(id, at, version, language, hash, Field("via") ?? string.Empty, Field("accountName") ?? string.Empty)
                    : null;

            string? Field(string name) => json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record CachedAnswer(long Length, DateTime WriteTimeUtc, string Version, HostAgreementAcceptance? Acceptance);
}
