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
/// <param name="MachineId">The computer it was accepted on, the id the hub gets too; <see cref="HostAgreementLog.Append"/> fills it in.</param>
/// <param name="Folder">The code of the HNMO folder, the one the hub gets too; <see cref="HostAgreementLog.Append"/> fills it in.</param>
/// <param name="IsOpened">Whether the page reported that the text was opened before the tick; <c>false</c>: not known.</param>
public sealed record HostAgreementAcceptance(Guid Id, DateTimeOffset AcceptedAtUtc, string Version, string Language, string TextHash, string Via, string AccountName, string MachineId = "", string Folder = "", bool IsOpened = false)
{
    /// <summary>Makes an acceptance of the current text.</summary>
    /// <param name="language">The language that was shown.</param>
    /// <param name="via">Where it was accepted.</param>
    /// <param name="accountName">The login name.</param>
    /// <param name="acceptedAtUtc">When; now, if not given.</param>
    /// <param name="isOpened">Whether the text was opened before the tick.</param>
    /// <returns>The acceptance.</returns>
    public static HostAgreementAcceptance OfCurrentText(string? language, string via, string accountName, DateTimeOffset? acceptedAtUtc = null, bool isOpened = false)
    {
        var text = HostAgreement.Text(language);
        return new HostAgreementAcceptance(Guid.NewGuid(), (acceptedAtUtc ?? DateTimeOffset.UtcNow).ToUniversalTime(), HostAgreement.Version, text.Language, text.Hash, via, accountName, IsOpened: isOpened);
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

    /// <summary>Whether a text is one of these.</summary>
    /// <param name="via">The text.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public static bool IsKnown(string? via) => via is Google or Offline or CommandLine or Update;
}

/// <summary>
/// The evidence of who accepted the host agreement and when: <c>save/host-agreement.jsonl</c>, one JSON line for each
/// acceptance, shared by all seasons of the folder. Lines are only ever added; nothing in HNMO changes or removes one.
/// Writers take the lock of <see cref="SharedStateFile"/>; readers need none.
/// An account is announced with a pending line before it is made and confirmed with a second one after: only the
/// confirmed line is an acceptance. An acceptance counts on the computer and in the folder it was made.
/// </summary>
public static class HostAgreementLog
{
    /// <summary>The file name in the save folder.</summary>
    public const string FileName = "host-agreement.jsonl";

    private static readonly ConcurrentDictionary<string, KnownLog> Answers = new(StringComparer.Ordinal);

    /// <summary>Gets the file in a save folder.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The path.</returns>
    public static string PathIn(string saveDirectory) => Path.Combine(Path.GetFullPath(saveDirectory), FileName);

    /// <summary>
    /// Adds an acceptance, once for each id. It is on the disk when this returns.
    /// </summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="acceptance">The acceptance.</param>
    /// <param name="lockWait">How long to wait for another writer.</param>
    /// <param name="isPending">Whether the account isn't made yet: the line then doesn't count.</param>
    /// <returns>The acceptance as it was written, with this computer and folder.</returns>
    /// <exception cref="IOException">It can't be written, or another program holds the file.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not write it.</exception>
    public static HostAgreementAcceptance Append(string saveDirectory, HostAgreementAcceptance acceptance, TimeSpan? lockWait = null, bool isPending = false)
    {
        ArgumentNullException.ThrowIfNull(acceptance);
        var file = PathIn(saveDirectory);
        using var fileLock = Lock(file, lockWait);
        var written = acceptance with
        {
            MachineId = acceptance.MachineId.Length > 0 ? acceptance.MachineId : HostMachineIdentity.MachineId,
            Folder = acceptance.Folder.Length > 0 ? acceptance.Folder : FolderIdentity.CodeForSaveDirectory(saveDirectory),
        };
        if (!isPending && Read(saveDirectory).Any(a => a.Id == written.Id))
        {
            return written;
        }

        var json = new JsonObject
        {
            ["id"] = written.Id.ToString("D"),
            ["acceptedAtUtc"] = written.AcceptedAtUtc.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
            ["version"] = written.Version,
            ["language"] = written.Language,
            ["textHash"] = written.TextHash,
            ["via"] = written.Via,
            ["accountName"] = written.AccountName,
            ["machine"] = written.MachineId,
            ["folder"] = written.Folder,
        };
        if (written.IsOpened)
        {
            json["opened"] = true;
        }

        if (isPending)
        {
            json["pending"] = true;
        }

        AppendLines(file, [json.ToJsonString()]);
        return written;
    }

    /// <summary>Reads all acceptances, oldest first; a damaged or a pending line is passed over.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The acceptances.</returns>
    /// <exception cref="IOException">The file exists but can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    public static IReadOnlyList<HostAgreementAcceptance> Read(string saveDirectory)
    {
        var file = PathIn(saveDirectory);
        return File.Exists(file) ? AcceptancesOf(LinesOf(ReadBytes(file)).Select(Parse)) : [];
    }

    /// <summary>Reads the acceptances made on this computer, in this folder; those of a copied folder's old host are left out.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The acceptances, oldest first.</returns>
    /// <exception cref="IOException">The file exists but can't be read.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not read it.</exception>
    public static IReadOnlyList<HostAgreementAcceptance> ReadOwn(string saveDirectory)
        => FolderIdentity.TryReadCodeForSaveDirectory(saveDirectory) is { } folder ? Read(saveDirectory).Where(a => IsOwn(a, folder)).ToList() : [];

    /// <summary>Gets the newest acceptance of the current agreement; a change another program made counts at once.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <returns>The acceptance, or <c>null</c> when none is known.</returns>
    public static HostAgreementAcceptance? FindCurrent(string saveDirectory) => TryFindCurrent(saveDirectory, null, out var acceptance) ? acceptance : null;

    /// <summary>Looks for the newest acceptance of the current agreement made on this computer, in this folder.</summary>
    /// <param name="saveDirectory">The save folder.</param>
    /// <param name="counts">What else an acceptance has to fulfil.</param>
    /// <param name="acceptance">The acceptance, or <c>null</c>.</param>
    /// <returns>
    /// <c>false</c>, when the log couldn't be read whole (another program holds it, a damaged line) and what is known
    /// holds no acceptance: it isn't certain then that nobody accepted.
    /// </returns>
    public static bool TryFindCurrent(string saveDirectory, Func<HostAgreementAcceptance, bool>? counts, out HostAgreementAcceptance? acceptance)
    {
        acceptance = null;
        var file = PathIn(saveDirectory);
        Answers.TryGetValue(file, out var known);
        var isWhole = true;
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists)
            {
                return true;
            }

            if (known is not { IsWhole: true } || known.Length != info.Length || known.WriteTimeUtc != info.LastWriteTimeUtc)
            {
                var lines = LinesOf(ReadBytes(file)).Select(Parse).ToList();
                var read = AcceptancesOf(lines);
                isWhole = lines.TrueForAll(line => line is not null);
                known = new KnownLog(info.Length, info.LastWriteTimeUtc, isWhole, isWhole || known is null ? read : known.Acceptances.UnionBy(read, a => a.Id).ToList());
                Answers[file] = known;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not readable for a moment (a backup, a virus scanner): what was read last still holds.
            isWhole = false;
        }

        var folder = FolderIdentity.TryReadCodeForSaveDirectory(saveDirectory);
        if (folder is null)
        {
            return isWhole && !File.Exists(Path.Combine(saveDirectory, FolderIdentity.InstallIdFileName));
        }

        acceptance = known?.Acceptances.LastOrDefault(a => a.Version == HostAgreement.Version && HostAgreement.IsCurrentHash(a.TextHash) && IsOwn(a, folder) && counts?.Invoke(a) is not false);
        return isWhole || acceptance is not null;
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
        var known = (File.Exists(file) ? LinesOf(ReadBytes(file)) : []).Select(Parse).OfType<ParsedLine>().Select(KeyOf).ToHashSet();
        var missing = LinesOf(backup).Where(line => Parse(line) is { } parsed && known.Add(KeyOf(parsed))).ToList();
        if (missing.Count > 0)
        {
            AppendLines(file, missing);
        }

        static (Guid Id, bool IsPending) KeyOf(ParsedLine line) => (line.Acceptance.Id, line.IsPending);
    }

    private static bool IsOwn(HostAgreementAcceptance acceptance, string folder)
        => string.Equals(acceptance.Folder, folder, StringComparison.OrdinalIgnoreCase)
            && (string.Equals(acceptance.MachineId, HostMachineIdentity.MachineId, StringComparison.OrdinalIgnoreCase)
                || string.Equals(acceptance.MachineId, HostMachineIdentity.LegacyMachineId, StringComparison.OrdinalIgnoreCase));

    private static List<HostAgreementAcceptance> AcceptancesOf(IEnumerable<ParsedLine?> lines)
        => lines.OfType<ParsedLine>().Where(line => !line.IsPending).Select(line => line.Acceptance).ToList();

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

    /// <summary>Reads a line; one with a field the hub wouldn't take is damaged and stands for nothing.</summary>
    private static ParsedLine? Parse(string line)
    {
        try
        {
            if (JsonNode.Parse(line) is not JsonObject json
                || !Guid.TryParseExact(Field("id"), "D", out var id)
                || !DateTimeOffset.TryParse(Field("acceptedAtUtc"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)
                || Field("version") is not { Length: > 0 and <= 32 } version
                || !char.IsAsciiLetterOrDigit(version[0])
                || !version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-')
                || Field("language") is not (HostAgreement.English or HostAgreement.Vietnamese)
                || Field("textHash") is not { Length: 64 } hash
                || !hash.All(char.IsAsciiHexDigit)
                || Field("via") is not { } via
                || !HostAgreementVia.IsKnown(via))
            {
                return null;
            }

            return new ParsedLine(
                new HostAgreementAcceptance(id, at, version, Field("language")!, hash, via, Field("accountName") ?? string.Empty, Field("machine") ?? string.Empty, Field("folder") ?? string.Empty, IsSet("opened")),
                IsSet("pending"));

            string? Field(string name) => json[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

            bool IsSet(string name) => json[name] is JsonValue value && value.TryGetValue<bool>(out var isSet) && isSet;
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Not JSON, or the same field twice.
            return null;
        }
    }

    private sealed record ParsedLine(HostAgreementAcceptance Acceptance, bool IsPending);

    private sealed record KnownLog(long Length, DateTime WriteTimeUtc, bool IsWhole, IReadOnlyList<HostAgreementAcceptance> Acceptances);
}
