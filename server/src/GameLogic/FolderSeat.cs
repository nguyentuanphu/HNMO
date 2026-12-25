// <copyright file="FolderSeat.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// The licence's folder limit for this program: while the HNMO developer's hub has it switched on
/// (<see cref="DeveloperHub.FolderLimitEnforced"/>), at most the licence's <c>folders</c> (1 without a licence, the free
/// build too) HNMO folders hold a seat on this computer at once (<see cref="FolderSeats"/>). A folder without a seat lets
/// no player log in (<see cref="LicensedPlayerLimit"/> allows 0), the admin panel says why, and the log says so once. It
/// is checked every <see cref="FolderSeats.Heartbeat"/>: once a seat is free, or the hub switches the limit off, the
/// folder takes players again without a restart. While the limit is off nothing happens: no seat file, no warning.
/// </summary>
public static class FolderSeat
{
    private const int FallbackSlotAttempts = 10;
    private static readonly Lock Sync = new();
    private static FolderSeats? _seats;
    private static ILogger? _logger;
    private static Timer? _timer;
    private static FolderSeatStatus _status = FolderSeatStatus.Off;
    private static bool _directoryFailed;
    private static IDisposable? _fallbackSlotLock;
    private static int _fallbackSlotIndex = -1;
    private static FolderSeats? _fallbackSeats;
    private static bool _developerMachineLogged;
    private static bool _subscribedToPolicyChanges;
    private static bool _left;
    private static bool _startsAgain;
    private static long _lastLoginCheck = long.MinValue / 2;

    /// <summary>Optional fallback lock directory override (tests only).</summary>
    internal static string? FallbackDirectoryOverrideForTests { get; set; }

    /// <summary>Gets the folder limit as this program saw it at its last heartbeat.</summary>
    public static FolderSeatStatus Status => Volatile.Read(ref _status);

    /// <summary>Gets a value indicating whether no player may log in to this folder now (the limit is on and no seat is free).</summary>
    public static bool IsBlocked => Status.IsBlocked;

    /// <summary>Sets this folder's seats; until then, and without a folder code, the limit never applies.</summary>
    /// <param name="seats">The seats of this computer for this folder.</param>
    /// <param name="logger">The log.</param>
    public static void Configure(FolderSeats? seats, ILogger? logger)
    {
        lock (Sync)
        {
            _seats = seats;
            _logger = logger;
            if (seats is null)
            {
                ReleaseFallbackLock();
                _developerMachineLogged = false;
            }

            UpdatePolicySubscriptionLocked(seats is not null);
        }
    }

    /// <summary>Checks now and then every <see cref="FolderSeats.Heartbeat"/>.</summary>
    public static void Start()
    {
        Evaluate();
        _timer ??= new Timer(_ => Beat(), null, FolderSeats.Heartbeat, FolderSeats.Heartbeat);
    }

    /// <summary>
    /// A login while no seat is free: looks again now (at most every two seconds) instead of at the next heartbeat, so the
    /// first player after the other folder stopped gets in.
    /// </summary>
    public static void RefreshForLogin()
    {
        var now = Environment.TickCount64;
        var last = Interlocked.Read(ref _lastLoginCheck);
        if (IsBlocked && now - last >= 2000 && Interlocked.CompareExchange(ref _lastLoginCheck, now, last) == last)
        {
            Beat();
        }
    }

    /// <summary>
    /// HNMO starts again right after this stop (a restart, a restore or an update): <see cref="Leave"/> then keeps the
    /// seat, so that a folder which waits doesn't take the place of one which is back in a moment.
    /// </summary>
    public static void KeepForRestart()
    {
        lock (Sync)
        {
            _startsAgain = true;
        }
    }

    /// <summary>
    /// This program has stopped its game servers and ends now: it gives its part of the folder's seat back, so that another
    /// HNMO folder can take players without waiting for <see cref="FolderSeats.Expiry"/>. It doesn't check or beat again,
    /// and where the limit is on it lets nobody in any more.
    /// </summary>
    public static void Leave()
    {
        lock (Sync)
        {
            if (_left)
            {
                return;
            }

            _left = true;
            _timer?.Dispose();
            _timer = null;
            UpdatePolicySubscriptionLocked(false);
            var status = _status;
            if (_seats is { } seats && status.Enforced)
            {
                Volatile.Write(ref _status, new FolderSeatStatus(true, false, status.Allowed, status.MachineId, []));
                if (!_startsAgain)
                {
                    seats.Leave();

                    // Where the usual directory can't be written, the seat is one of these two.
                    _fallbackSeats?.Leave();
                    _fallbackSlotLock?.Dispose();
                    _fallbackSlotLock = null;
                    _fallbackSlotIndex = -1;
                }
            }
        }
    }

    /// <summary>One timer tick or policy-change trigger: never lets an error leave the thread (it would end the server).</summary>
    private static void Beat()
    {
        try
        {
            Evaluate();
        }
        catch (Exception ex)
        {
            ILogger? logger;
            lock (Sync)
            {
                logger = _logger;
            }

            logger?.LogWarning(ex, "HNMO licence: the folder seat check failed; it tries again at the next beat.");
        }
    }

    private static void OnFeaturePolicyChanged(object? sender, HNMO.Integrity.EffectiveFeaturePolicyState state)
    {
        _ = sender;
        _ = state;
        Beat();
    }

    private static void UpdatePolicySubscriptionLocked(bool subscribe)
    {
        if (subscribe && !_subscribedToPolicyChanges)
        {
            DeveloperHub.FeaturePolicyChanged += OnFeaturePolicyChanged;
            _subscribedToPolicyChanges = true;
        }
        else if (!subscribe && _subscribedToPolicyChanges)
        {
            DeveloperHub.FeaturePolicyChanged -= OnFeaturePolicyChanged;
            _subscribedToPolicyChanges = false;
        }
    }

    /// <summary>Beats and checks the seat using the live clock and shared feature-policy cache.</summary>
    /// <returns>The status.</returns>
    public static FolderSeatStatus Evaluate()
        => EvaluateCore(DateTime.UtcNow, useLiveCache: true);

    /// <summary>Beats and checks the seat: whether the limit is on, and whether this folder holds a seat.</summary>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The status.</returns>
    public static FolderSeatStatus Evaluate(DateTime nowUtc)
        => EvaluateCore(nowUtc, useLiveCache: false);

    private static FolderSeatStatus EvaluateCore(DateTime nowUtc, bool useLiveCache)
    {
        lock (Sync)
        {
            var previous = _status;
            if (_left)
            {
                return previous;
            }

            if (_seats is not { } seats)
            {
                if (previous.Enforced)
                {
                    ReleaseFallbackLock();
                }

                _developerMachineLogged = false;
                Volatile.Write(ref _status, FolderSeatStatus.Off);
                return FolderSeatStatus.Off;
            }

            var (enforced, exempt) = useLiveCache
                ? DeveloperHub.EvaluateFolderLimit()
                : DeveloperHub.EvaluateFolderLimit(nowUtc);
            if (!enforced)
            {
                if (previous.Enforced)
                {
                    seats.Release();
                    ReleaseFallbackLock();
                    _logger?.LogInformation("HNMO licence: the HNMO developer switched the folder limit off; this folder runs freely.");
                }

                if (exempt)
                {
                    if (_logger is { } exemptLogger && !_developerMachineLogged)
                    {
                        _developerMachineLogged = true;
                        exemptLogger.LogInformation("Developer machine: no folder limit");
                    }
                }
                else
                {
                    _developerMachineLogged = false;
                }

                Volatile.Write(ref _status, FolderSeatStatus.Off);
                return FolderSeatStatus.Off;
            }

            _developerMachineLogged = false;

            var allowed = LicensedPlayerLimit.FoldersAllowed(nowUtc);
            FolderSeatStatus status;
            try
            {
                var result = seats.Refresh(allowed);
                ReleaseFallbackLock();
                status = new FolderSeatStatus(true, result.HasSeat, result.Allowed, seats.MachineId, result.OtherHolders);
                _directoryFailed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // When the primary seats directory cannot be written, a fallback slot decides: the first folder acquires it
                // for all of its realms and starts cleanly; additional folders fail closed.
                var hasFallbackSeat = TryAcquireOrKeepFallbackSlot(seats, allowed);
                if (!_directoryFailed)
                {
                    if (hasFallbackSeat)
                    {
                        _logger?.LogWarning(ex, "HNMO licence: the folder seats in {Directory} can't be written; this folder acquired a local fallback seat.", seats.Directory);
                    }
                    else
                    {
                        _logger?.LogWarning(ex, "HNMO licence: the folder seats in {Directory} can't be written and no fallback seat is available; blocking logins (fail closed).", seats.Directory);
                    }
                }

                _directoryFailed = true;
                status = new FolderSeatStatus(true, hasFallbackSeat, allowed, seats.MachineId, hasFallbackSeat ? [] : ["seat directory unavailable"]);
            }

            Volatile.Write(ref _status, status);
            Report(previous, status, seats);
            return status;
        }
    }

    /// <summary>Lets the next login look for a seat at once; for tests.</summary>
    internal static void ForgetLastLoginCheckForTests() => Interlocked.Exchange(ref _lastLoginCheck, long.MinValue / 2);

    /// <summary>Forgets the seats and the status; for tests.</summary>
    internal static void Reset()
    {
        lock (Sync)
        {
            UpdatePolicySubscriptionLocked(false);
            _seats = null;
            _left = false;
            _startsAgain = false;
            ForgetLastLoginCheckForTests();
            _logger = null;
            _directoryFailed = false;
            _developerMachineLogged = false;
            ReleaseFallbackLock();
            Volatile.Write(ref _status, FolderSeatStatus.Off);
        }
    }

    /// <summary>The name of a computer-wide fallback slot.</summary>
    /// <param name="machineId">This computer's id.</param>
    /// <param name="index">The slot, from 0.</param>
    /// <returns>The name.</returns>
    internal static string SlotNameOf(string machineId, int index) => $"hnmo-seat-{machineId}-{index}";

    private static bool TryAcquireOrKeepFallbackSlot(FolderSeats seats, int allowed)
    {
        var slots = Math.Max(1, allowed);
        if (_fallbackSlotLock is not null)
        {
            if (_fallbackSlotIndex >= 0 && _fallbackSlotIndex < slots)
            {
                JoinLowerSlot(seats);
                return true;
            }

            // Allowed shrunk below the held slot index; release and re-acquire within [0, slots).
            ReleaseFallbackLock();
        }

        if (FallbackDirectoryOverrideForTests is null)
        {
            // Asked of the system itself first: it needs no writable folder, so only another folder that really runs blocks this one.
            for (var attempt = 1; ; attempt++)
            {
                var outcome = TrySlots(seats, slots, isLastAttempt: attempt == FallbackSlotAttempts);
                if (outcome == ComputerWideSlot.Outcome.Taken)
                {
                    JoinLowerSlot(seats);
                    return true;
                }

                if (outcome == ComputerWideSlot.Outcome.Unavailable)
                {
                    break;
                }

                if (attempt == FallbackSlotAttempts)
                {
                    return false;
                }

                // The realms of a folder start together: the one that is taking the slot right now may be this folder's.
                Thread.Sleep(20);
            }
        }

        var dir = FallbackDirectoryOverrideForTests ?? ResolveFallbackDirectory();
        if (string.IsNullOrWhiteSpace(dir) || !TryEnsureFallbackDirectory(dir))
        {
            return false;
        }

        try
        {
            _fallbackSeats ??= new FolderSeats(dir, seats.MachineId, seats.FolderCode, seats.FolderPath, legacyFolderCode: seats.LegacyFolderCode);
            return _fallbackSeats.Refresh(slots).HasSeat;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Joins the slot this folder's other realms hold, or takes a free one. A slot that is held without being known as another
    /// folder's may be the one a realm of this folder is just taking: only the last attempt goes on to the next slot then.
    /// </summary>
    private static ComputerWideSlot.Outcome TrySlots(FolderSeats seats, int slots, bool isLastAttempt)
    {
        for (var i = 0; i < slots; i++)
        {
            if (ComputerWideSlot.TryShare(SlotNameOf(seats.MachineId, i), seats.FolderCode, out var shared))
            {
                (_fallbackSlotLock, _fallbackSlotIndex) = (shared, i);
                return ComputerWideSlot.Outcome.Taken;
            }
        }

        var result = ComputerWideSlot.Outcome.Unavailable;
        for (var i = 0; i < slots; i++)
        {
            var outcome = ComputerWideSlot.TryTake(SlotNameOf(seats.MachineId, i), seats.FolderCode, out var slot);
            if (outcome == ComputerWideSlot.Outcome.Taken)
            {
                (_fallbackSlotLock, _fallbackSlotIndex) = (slot, i);
                return outcome;
            }

            if (outcome == ComputerWideSlot.Outcome.HeldElsewhere)
            {
                result = outcome;
                if (!isLastAttempt && !ComputerWideSlot.IsAnotherFolders(SlotNameOf(seats.MachineId, i), seats.FolderCode))
                {
                    break;
                }
            }
        }

        return result;
    }

    /// <summary>A folder needs one slot: when its other realms hold a lower one, this realm joins it and gives its own back.</summary>
    private static void JoinLowerSlot(FolderSeats seats)
    {
        for (var i = 0; i < _fallbackSlotIndex; i++)
        {
            if (ComputerWideSlot.TryShare(SlotNameOf(seats.MachineId, i), seats.FolderCode, out var shared))
            {
                _fallbackSlotLock?.Dispose();
                (_fallbackSlotLock, _fallbackSlotIndex) = (shared, i);
            }
        }
    }

    /// <summary>
    /// Resolves the machine-wide fallback seat directory (never <see cref="Path.GetTempPath"/>, <c>$TMPDIR</c>, <c>/var/tmp</c>, or <c>$HOME</c>).
    /// Returns <see langword="null"/> when no safe machine-wide directory is writable so callers fail closed.
    /// </summary>
    /// <returns>Machine-wide fallback directory path, or <see langword="null"/>.</returns>
    internal static string? ResolveFallbackDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return string.IsNullOrWhiteSpace(programData) ? null : Path.Combine(programData, "HNMO", "seats-fallback");
        }

        const string systemFallback = "/var/lib/hnmo/seats-fallback";
        return TryEnsureWritableFallbackDirectory(systemFallback) ? systemFallback : null;
    }

    private static bool TryEnsureFallbackDirectory(string dir)
    {
        try
        {
            if (IsSymlink(dir))
            {
                return false;
            }

            var existed = Directory.Exists(dir);
            Directory.CreateDirectory(dir);
            if (!existed && (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS()))
            {
                File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            return !IsSymlink(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryEnsureWritableFallbackDirectory(string dir)
    {
        if (!TryEnsureFallbackDirectory(dir))
        {
            return false;
        }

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
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                };
                using var fs = new FileStream(probePath, opts);
            }
            else
            {
                using var fs = new FileStream(probePath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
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

    private static bool IsSymlink(string path)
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

    private static void ReleaseFallbackLock()
    {
        _fallbackSlotLock?.Dispose();
        _fallbackSlotLock = null;
        _fallbackSlotIndex = -1;
        _fallbackSeats?.Release();
        _fallbackSeats = null;
    }

    private static void Report(FolderSeatStatus previous, FolderSeatStatus now, FolderSeats seats)
    {
        if (_logger is not { } logger || (previous.Enforced == now.Enforced && previous.HasSeat == now.HasSeat))
        {
            return;
        }

        if (now.HasSeat)
        {
            logger.LogInformation(
                "HNMO licence: the folder limit is on; this HNMO folder ({Folder}) holds a seat on this computer (id {MachineId}), {Allowed} folder(s) may run at once. Players can log in.",
                seats.FolderPath,
                now.MachineId,
                now.Allowed);
            return;
        }

        logger.LogWarning(
            "HNMO licence: this HNMO folder ({Folder}) has no seat on this computer (id {MachineId}): the licence lets {Allowed} HNMO folder(s) run at once and these already do: {Holders}. No player can log in here until one of them stops (checked every {Seconds} seconds) or a licence allows more folders.",
            seats.FolderPath,
            now.MachineId,
            now.Allowed,
            string.Join("; ", now.OtherHolders),
            (int)FolderSeats.Heartbeat.TotalSeconds);
    }
}
