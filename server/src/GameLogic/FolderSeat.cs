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
    private static readonly Lock Sync = new();
    private static FolderSeats? _seats;
    private static ILogger? _logger;
    private static Timer? _timer;
    private static FolderSeatStatus _status = FolderSeatStatus.Off;
    private static bool _directoryFailed;
    private static bool _developerMachineLogged;
    private static bool _subscribedToPolicyChanges;
    private static bool _left;
    private static bool _startsAgain;
    private static FileStream? _fallbackSlotLock;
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
                // When the primary seats directory cannot be written, enforce exclusive fallback slot locks:
                // the first folder acquires a slot and starts cleanly; additional folders fail closed.
                var hasFallbackSeat = TryAcquireOrKeepFallbackSlot(seats.MachineId, allowed);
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

    private static bool TryAcquireOrKeepFallbackSlot(string machineId, int allowed)
    {
        if (_fallbackSlotLock is not null)
        {
            return true;
        }

        var dir = FallbackDirectoryOverrideForTests ?? Path.Combine(Path.GetTempPath(), "hnmo-seats-fallback");
        try
        {
            Directory.CreateDirectory(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        var slots = Math.Max(1, allowed);
        for (var i = 0; i < slots; i++)
        {
            var path = Path.Combine(dir, $"{machineId}.slot-{i}.lock");
            try
            {
                _fallbackSlotLock = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Slot already held by another folder (or inaccessible); try next slot up to allowed.
            }
        }

        return false;
    }

    private static void ReleaseFallbackLock()
    {
        _fallbackSlotLock?.Dispose();
        _fallbackSlotLock = null;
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
