// <copyright file="FolderSeats.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// The seats of one computer: at most as many HNMO folders as the licence allows hold one at the same time. A seat is a
/// small file per folder, <c>&lt;machine id&gt;.&lt;folder code&gt;.seat</c>, in a directory every user of the computer can
/// write (<see cref="DefaultDirectory"/>), with the time the folder started running (<c>since</c>: the earliest process
/// start of its live programs) and its last heartbeat (<c>beat</c>). Every program of a folder (Season 6.3, Season 9, the
/// Arena) writes the same file, so they share one seat; each keeps the earlier of the file's <c>since</c> and its own
/// start. The file also lists the live programs (<c>programs</c>): one which stops takes itself out, and the last one takes
/// the file away, so that a waiting folder gets the place at once (<see cref="Leave"/>). The folders whose files have a heartbeat of the last <see cref="Expiry"/> are lined up by <c>since</c> (then by
/// folder code): the first ones, up to the folders allowed, hold a seat, the others wait. So when the hub switches the
/// limit on, the folder which has been running longest keeps its seat, whichever asked first. A program which dies stops
/// beating without taking itself out, and its folder's place is free after <see cref="Expiry"/>; a program whose own heartbeat lapsed that long
/// lines up again from then, as if it had just started.
/// </summary>
/// <remarks>
/// Only plain files: written beside and renamed into place (atomic on Windows, macOS and Linux), read with every share
/// mode so a rename is never blocked, timestamps inside them rather than the file system's. No named mutex or other
/// API of one system.
/// </remarks>
public sealed class FolderSeats
{
    /// <summary>How long a folder's seat lasts without a heartbeat.</summary>
    public static readonly TimeSpan Expiry = TimeSpan.FromMinutes(2);

    /// <summary>How often a program beats (and checks whether its folder got a seat).</summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(30);

    private const string Extension = ".seat";

    /// <summary>
    /// The entry for programs which may run without being listed: of a version which didn't list itself, or lost from the
    /// file because it couldn't be read or locked. It keeps the seat for <see cref="Expiry"/>.
    /// </summary>
    private const string UnlistedProgram = "unlisted";

    /// <summary>How long a program which stops waits for the lock: it must not hold up the end of the server.</summary>
    private static readonly TimeSpan LeaveLockWait = TimeSpan.FromSeconds(1);

    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private static readonly Lazy<DateTime> ThisProcessStart = new(ReadProcessStart);

    private readonly Func<DateTime> _utcNow;

    private readonly DateTime _processStart;

    private DateTime _started;

    private readonly Func<long> _tickMs;

    private readonly string _program;

    private long? _lastTick;

    private DateTime? _lastSince;

    /// <summary>Initializes a new instance of the <see cref="FolderSeats"/> class.</summary>
    /// <param name="directory">The directory of the seats (<see cref="DefaultDirectory"/>; another one in tests).</param>
    /// <param name="machineId">This computer's id (<c>PlayerLicense.MachineId</c>): the seats are kept per computer.</param>
    /// <param name="folderCode">This folder's code (<c>FolderIdentity</c>).</param>
    /// <param name="folderPath">This folder's path, shown to the other folders' admin panels.</param>
    /// <param name="utcNow">The clock (tests).</param>
    /// <param name="processStartUtc">When this program started (UTC); none: this process's start time (tests give one).</param>
    /// <param name="tickMs">The steady clock, in milliseconds (tests); none: the system's.</param>
    /// <param name="legacyFolderCode">
    /// This folder's code as versions up to 1.0.5 made it (<see cref="FolderIdentity.LegacyCodeOf"/>): a seat file of that
    /// code is this folder's own (written before an upgrade), so its start is kept and the file is taken over, not counted
    /// as another folder.
    /// </param>
    /// <param name="program">This program's name in the seat file (tests); none: its process id and start.</param>
    public FolderSeats(string directory, string machineId, string folderCode, string folderPath, Func<DateTime>? utcNow = null, DateTime? processStartUtc = null, Func<long>? tickMs = null, string? legacyFolderCode = null, string? program = null)
    {
        this.LegacyFolderCode = string.IsNullOrEmpty(legacyFolderCode) ? null : SafeName(legacyFolderCode);
        this.Directory = directory;
        this.MachineId = SafeName(machineId);
        this.FolderCode = SafeName(folderCode);
        this.FolderPath = folderPath;
        this._utcNow = utcNow ?? (() => DateTime.UtcNow);
        this._tickMs = tickMs ?? (utcNow is null ? () => Environment.TickCount64 : () => this._utcNow().Ticks / TimeSpan.TicksPerMillisecond);
        this._processStart = processStartUtc ?? ThisProcessStart.Value;
        this._started = this._processStart;
        this._program = program ?? FormattableString.Invariant($"{Environment.ProcessId}-{ThisProcessStart.Value.Ticks}");
    }

    /// <summary>Gets the directory of the seats.</summary>
    public string Directory { get; }

    /// <summary>Gets this computer's id.</summary>
    public string MachineId { get; }

    /// <summary>Gets this folder's code.</summary>
    public string FolderCode { get; }

    /// <summary>Gets this folder's code up to 1.0.5, if it differs; <c>null</c> otherwise.</summary>
    public string? LegacyFolderCode { get; }

    /// <summary>Gets this folder's path.</summary>
    public string FolderPath { get; }

    /// <summary>Gets this folder's seat file.</summary>
    public string OwnFile => Path.Combine(this.Directory, $"{this.MachineId}.{this.FolderCode}{Extension}");

    /// <summary>
    /// Gets the directory every user of the computer can write: on Windows <c>%ProgramData%\HNMO\seats</c>; elsewhere
    /// <c>/var/tmp/hnmo-seats</c> (kept across restarts), or <c>/tmp/hnmo-seats</c> where there is no <c>/var/tmp</c>.
    /// </summary>
    /// <returns>The directory.</returns>
    public static string DefaultDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "HNMO", "seats");
        }

        return System.IO.Directory.Exists("/var/tmp") ? "/var/tmp/hnmo-seats" : "/tmp/hnmo-seats";
    }

    /// <summary>
    /// Beats for this folder and tells whether it holds a seat: it does when fewer than <paramref name="allowed"/> folders
    /// with a live seat file started running before it (equal times: the lower folder code first). Seat files without a
    /// heartbeat for <see cref="Expiry"/> are removed.
    /// </summary>
    /// <param name="allowed">The folders allowed at once (the licence's <c>folders</c>; 1 without a licence).</param>
    /// <returns>Whether this folder holds a seat, and the folders which hold one.</returns>
    /// <exception cref="IOException">The seats' directory or this folder's file can't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">This user may not write in the seats' directory.</exception>
    public FolderSeatResult Refresh(int allowed)
    {
        allowed = Math.Max(1, allowed);
        EnsureDirectory(this.Directory);

        // The computer's lock is held from the first read to the last delete: two programs (of one folder or of two) never
        // read the same files, decide, and then write over each other's newer heartbeat or earlier start, and a stale
        // file removed here is never a fresh one written meanwhile. Not had within its wait: go on without (fail open).
        using var guard = this.TakeLock();
        var now = this._utcNow();
        var tick = this._tickMs();
        if (this._lastTick is { } last && !(tick - last < Expiry.TotalMilliseconds))
        {
            // This program didn't beat for the expiry (it hung): the others saw it gone, so it lines up again from now
            // instead of taking a seat back from a folder which got it meanwhile. Measured on the steady clock: a clock set
            // back or forward doesn't count as a hang.
            this._started = now;
            this._lastSince = null;
        }

        this._lastTick = tick;
        // Not limited to "not after now": with the clock set back every start is after it, and moving the younger folders'
        // starts to now would put them ahead of the older ones.
        var started = this._started;
        var hadFile = File.Exists(this.OwnFile);
        var own = ReadSeat(this.OwnFile);
        var ownIsLive = own is not null && IsLive(own, now, tick);
        var since = ownIsLive && own!.Since < started ? own.Since : started;
        if (this._lastSince is { } mine && mine < since)
        {
            // The file is gone or can't be read, but this program never stopped beating: the folder keeps its place.
            since = mine;
        }

        if (this.LegacyFolderCode is { } legacy && legacy != this.FolderCode)
        {
            // The seat this folder held under its code up to 1.0.5 (before the upgrade): its start counts, the file goes.
            var legacyFile = Path.Combine(this.Directory, $"{this.MachineId}.{legacy}{Extension}");
            if (ReadSeat(legacyFile) is { } previous && IsLive(previous, now, tick) && previous.Since < since)
            {
                since = previous.Since;
                hadFile = true;
            }

            try
            {
                File.Delete(legacyFile);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left to expire; it is not counted below either way.
            }
        }

        this._lastSince = since;
        var programs = this.OtherPrograms(own, tick);
        if (guard is null || (hadFile && !ownIsLive))
        {
            // Another program of the folder may be missing in this list.
            programs[UnlistedProgram] = tick;
        }

        programs[this._program] = tick;
        this.Write(new SeatRecord { Folder = this.FolderCode, Machine = this.MachineId, Path = this.FolderPath, Since = since, Beat = now, Tick = tick, Programs = programs });

        var line = this.Live(now, tick, removeStale: true)
            .Where(s => s.Folder != this.FolderCode && s.Folder != this.LegacyFolderCode)
            .Append(new SeatRecord { Folder = this.FolderCode, Machine = this.MachineId, Path = this.FolderPath, Since = since, Beat = now, Tick = tick })
            .OrderBy(s => s.Since)
            .ThenBy(s => s.Folder, StringComparer.Ordinal)
            .ToList();
        var place = line.FindIndex(s => s.Folder == this.FolderCode);
        var holders = line.Take(allowed).ToList();
        return new FolderSeatResult(place < allowed, allowed, place, holders.Where(s => s.Folder != this.FolderCode).Select(s => s.Path ?? s.Folder).ToList());
    }

    /// <summary>Gives this folder's seat up at once (the folder limit was switched off).</summary>
    public void Release()
    {
        // Switched on again later, the folder lines up by its start once more.
        this._lastTick = null;
        this._lastSince = null;
        this._started = this._processStart;
        try
        {
            using var guard = this.TakeLock();
            File.Delete(this.OwnFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It ends by itself after the expiry.
        }
    }

    /// <summary>
    /// Takes this program out of its folder's seat, because it has stopped: no player is in it any more and it doesn't beat
    /// again. The last program of the folder takes the seat file away, so another folder gets the place at its next check
    /// instead of after <see cref="Expiry"/>. While another program of the folder may still run, the seat stays, for as
    /// long as that one beats. In doubt nothing changes, and the seat ends by itself after the expiry.
    /// </summary>
    public void Leave()
    {
        try
        {
            using var guard = this.TakeLock(LeaveLockWait);
            if (guard is null || ReadSeat(this.OwnFile) is not { Programs: { } listed } own || !listed.ContainsKey(this._program))
            {
                return;
            }

            var tick = this._tickMs();
            var others = this.OtherPrograms(own, tick);
            if (others.Count == 0)
            {
                File.Delete(this.OwnFile);
                return;
            }

            // The seat lives as long as the others' own heartbeats, not for this program's last one.
            var last = others.Values.Max();
            own.Programs = others;
            own.Beat = this._utcNow() - TimeSpan.FromMilliseconds(tick - last);
            own.Tick = last;
            this.Write(own);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // It ends by itself after the expiry.
        }
    }

    /// <summary>The computer's lock file (beside the seats; its name doesn't end in <c>.seat</c>).</summary>
    internal string LockFile => Path.Combine(this.Directory, $"{this.MachineId}.lock");

    /// <summary>The live programs of the folder without this one, each with its last heartbeat on the steady clock.</summary>
    private Dictionary<string, long> OtherPrograms(SeatRecord? own, long tick)
    {
        // A file without a list was written by a version which doesn't make one: its program may still run.
        var programs = own is null ? [] : own.Programs ?? new Dictionary<string, long> { [UnlistedProgram] = own.Tick > 0 ? own.Tick : tick };
        return programs
            .Where(p => p.Key != this._program && tick >= p.Value && tick - p.Value < Expiry.TotalMilliseconds)
            .ToDictionary(p => p.Key, p => p.Value);
    }

    private IDisposable? TakeLock(TimeSpan? wait = null)
    {
        try
        {
            // SharedStateFile.Lock takes <file>.lock of the file it is given, so that is the file every user must be able to open.
            var taken = SharedStateFile.LockFileOf(this.LockFile);
            if (!OperatingSystem.IsWindows() && !File.Exists(taken) && System.IO.Directory.Exists(this.Directory))
            {
                // Made by one user, taken by every user of the computer: rw for all (best effort).
                using (new FileStream(taken, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                }

                File.SetUnixFileMode(taken, (UnixFileMode)0b110_110_110);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // The lock below still works for this user.
        }

        return SharedStateFile.Lock(this.LockFile, wait);
    }

    /// <summary>The live seat files of this computer.</summary>
    /// <param name="nowUtc">The time.</param>
    /// <param name="tick">The steady clock (milliseconds).</param>
    /// <param name="removeStale">Whether to remove the files without a heartbeat for <see cref="Expiry"/>.</param>
    /// <returns>The seats.</returns>
    internal List<SeatRecord> Live(DateTime nowUtc, long tick, bool removeStale)
    {
        var live = new List<SeatRecord>();
        if (!System.IO.Directory.Exists(this.Directory))
        {
            return live;
        }

        foreach (var file in System.IO.Directory.EnumerateFiles(this.Directory, $"{this.MachineId}.*{Extension}"))
        {
            var seat = ReadSeat(file);
            if (seat is not null && IsLive(seat, nowUtc, tick) && seat.Folder is { Length: > 0 })
            {
                live.Add(seat);
                continue;
            }

            if (removeStale && (seat is not null || IsOldFile(file, nowUtc)))
            {
                try
                {
                    File.Delete(file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Another user's file without the right to remove it: it is ignored all the same.
                }
            }
        }

        return live;
    }

    /// <summary>This process's start time (UTC), read once; where the system doesn't tell it, the time of the first read.</summary>
    /// <returns>The time.</returns>
    private static DateTime ReadProcessStart()
    {
        try
        {
            using var process = Process.GetCurrentProcess();
            return process.StartTime.ToUniversalTime();
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or Win32Exception or PlatformNotSupportedException)
        {
            return DateTime.UtcNow;
        }
    }

    /// <summary>
    /// Whether the seat's last heartbeat is within the expiry. Measured on the steady clock (milliseconds since the system
    /// started, the same for every program of the computer) so that a wall clock set back or forward doesn't free a running
    /// folder's seat or keep a dead one. Where the file has none (an earlier version) or the system restarted since (the
    /// steady clock is lower), the wall clock decides, in both directions.
    /// </summary>
    private static bool IsLive(SeatRecord seat, DateTime nowUtc, long tick)
        => seat.Tick > 0 && tick >= seat.Tick
            ? tick - seat.Tick < Expiry.TotalMilliseconds
            : nowUtc - seat.Beat < Expiry && seat.Beat - nowUtc < Expiry;

    private static bool IsOldFile(string file, DateTime nowUtc)
    {
        try
        {
            return nowUtc - File.GetLastWriteTimeUtc(file) >= Expiry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static SeatRecord? ReadSeat(string file)
    {
        // A read can meet a file the system holds for a moment (a rename, a virus scanner): look again a few times, or the
        // seat's start would be lost to "no file" and the folder would line up behind the others.
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return JsonSerializer.Deserialize<SeatRecord>(stream, JsonOptions);
            }
            catch (FileNotFoundException)
            {
                return null;
            }
            catch (DirectoryNotFoundException)
            {
                return null;
            }
            catch (IOException) when (attempt < 4)
            {
                System.Threading.Thread.Sleep(20);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        return null;
    }

    private static string SafeName(string value)
    {
        var safe = new string(value.Where(char.IsAsciiLetterOrDigit).ToArray()).ToLowerInvariant();
        return safe.Length > 0 ? safe : "unknown";
    }

    /// <summary>Makes the directory, writable by every user of the computer.</summary>
    /// <param name="directory">The directory.</param>
    private static void EnsureDirectory(string directory)
    {
        if (System.IO.Directory.Exists(directory))
        {
            return;
        }

        System.IO.Directory.CreateDirectory(directory);
        try
        {
            if (OperatingSystem.IsWindows())
            {
                LetEveryUserWrite(directory);
            }
            else
            {
                // rwx for everyone and no sticky bit: any user's program may replace or remove a seat file.
                File.SetUnixFileMode(directory, (UnixFileMode)0b111_111_111);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException)
        {
            // Another program made it first, or the system refuses: the seats work for this user all the same.
        }
    }

    [SupportedOSPlatform("windows")]
    private static void LetEveryUserWrite(string directory)
    {
        var info = new DirectoryInfo(directory);
        var security = info.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(
            new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null),
            FileSystemRights.Modify,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
            PropagationFlags.None,
            AccessControlType.Allow));
        info.SetAccessControl(security);
    }

    private void Write(SeatRecord seat)
    {
        var temporary = Path.Combine(this.Directory, $"{this.MachineId}.{this.FolderCode}.{Environment.ProcessId}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(seat, JsonOptions));
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    File.Move(temporary, this.OwnFile, overwrite: true);
                    break;
                }
                catch (Exception ex) when (attempt < 11 && (ex is IOException or UnauthorizedAccessException))
                {
                    // On Windows, another process or antivirus scan may briefly hold OwnFile during overwrite.
                    System.Threading.Thread.Sleep(10 * (attempt + 1));
                }
            }
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // left behind; harmless
            }
        }
    }

    /// <summary>A folder's seat file.</summary>
    internal sealed class SeatRecord
    {
        /// <summary>Gets or sets the folder's code.</summary>
        public string Folder { get; set; } = string.Empty;

        /// <summary>Gets or sets the computer's id.</summary>
        public string Machine { get; set; } = string.Empty;

        /// <summary>Gets or sets the folder's path.</summary>
        public string? Path { get; set; }

        /// <summary>
        /// Gets or sets when the folder started running (UTC): the earliest process start of its live programs. Files of
        /// earlier versions hold the time the folder first asked; they line up by it all the same.
        /// </summary>
        public DateTime Since { get; set; }

        /// <summary>Gets or sets the last heartbeat (UTC).</summary>
        public DateTime Beat { get; set; }

        /// <summary>Gets or sets the steady clock at the last heartbeat (milliseconds since the system started); 0: not known.</summary>
        public long Tick { get; set; }

        /// <summary>Gets or sets the folder's programs, each with its last heartbeat on the steady clock; <c>null</c>: written by an earlier version.</summary>
        public Dictionary<string, long>? Programs { get; set; }
    }
}
