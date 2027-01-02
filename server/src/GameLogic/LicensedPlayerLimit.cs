// <copyright file="LicensedPlayerLimit.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Text;
using System.Threading;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Security.Core;

/// <summary>
/// How many players may be in the game at once in the whole HNMO folder, as the folder's license allows (set at startup;
/// 10 without a license). One limit for every program together (owner, 2026-11-21): Season 6.3, Season 9 and the Arena
/// share it through the shared database, where each program publishes the accounts holding a place
/// (<see cref="IArenaShared.PublishLicensed"/>). Counted per account: a login of an account that is already in, here or
/// in another program, takes no extra place. Bots which the server plays itself don't count. Everybody who logs in from a
/// client does, whatever account it is; each session of a template account takes its own place. Part of the login itself, so it
/// can't be switched off like a plug-in.
/// </summary>
public static class LicensedPlayerLimit
{
    /// <summary>The players at once without a license.</summary>
    public const int DefaultMaximum = 10;

    private static readonly Dictionary<string, Player?> Admitted = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock Sync = new();
    private static readonly Lock ElsewhereSync = new();

    // The limit in force and the one it was derived from belong together: read and written as a pair.
    private static readonly Lock LimitSync = new();
    private const int NoneDerived = -1;
    private static readonly TimeSpan LicenceReloadInterval = TimeSpan.FromSeconds(30);
    private static int _maximum = DefaultMaximum;
    private static int _derivedMaximum = NoneDerived;
    private static byte[]? _licenceBytes;
    private static Func<byte[]?>? _licenceFileReader;
    private static long _nextLicenceReload;
    private static volatile bool _wasLicenceUnreadable;

    // What the last try found while the file couldn't be read at the start: a file that is no valid licence, or none at all.
    private static volatile byte[]? _otherLicenceContent;
    private static volatile bool _isLicenceFileGone;
    private static Func<IntegrityStatus>? _integrityStatusProvider;
    private static Func<byte[]?, DateOnly, PlayerLicense>? _licenseEvaluator;
    private static Func<byte[]?, DateOnly, string, PlayerLicense>? _boundLicenseEvaluator;
    private static bool _hasVerificationContext;
    private static IReadOnlyCollection<string> _elsewhere = [];
    private static DateTime _elsewhereReadUtc = DateTime.MinValue;
    private static int _publishing;
    private static int _publishAgain;
    private static Timer? _heartbeat;
    private static int _lastNotifiedMaximum = DefaultMaximum;

    /// <summary>
    /// Occurs when the effective licensed maximum player limit changes at runtime.
    /// </summary>
    public static event Action<int>? MaximumChanged;

    /// <summary>
    /// Gets or sets the players allowed at once (at least 1), always bounded by independent re-verification
    /// of build integrity, signed licence, withdrawal state, and developer-hub reachability.
    /// </summary>
    public static int Maximum
    {
        get => ResolveEffectiveMaximum(DateTime.UtcNow);
        set
        {
            lock (LimitSync)
            {
                _derivedMaximum = NoneDerived;
                _maximum = Math.Max(1, value);
            }

            NotifyMaximumChanged(ResolveEffectiveMaximum(DateTime.UtcNow));
        }
    }

    /// <summary>
    /// Gets or sets who the folder's license is for (<c>null</c> without a valid license); bug reports sent to the HNMO
    /// developer name it.
    /// </summary>
    public static string? Licensee { get; set; }

    /// <summary>
    /// Gets the number of accounts in the game now.
    /// </summary>
    public static int Count
    {
        get
        {
            lock (Sync)
            {
                return Admitted.Count;
            }
        }
    }

    /// <summary>
    /// Gets the number of accounts in the game now in every program of the folder (this one and those the others
    /// published, each account once).
    /// </summary>
    public static int TotalCount
    {
        get
        {
            var elsewhere = Elsewhere();
            lock (Sync)
            {
                return Admitted.Keys.Union(elsewhere, StringComparer.OrdinalIgnoreCase).Count();
            }
        }
    }

    /// <summary>
    /// Gets a value indicating whether the current runtime licence holds a verified non-tampered entitlement
    /// (raised player limit or active commercial add-on) within grace.
    /// </summary>
    public static bool HasVerifiedEntitlement { get; private set; }

    /// <summary>
    /// Gets a value indicating whether a paid licence is kept at the community limit only because the HNMO developer's hub
    /// couldn't confirm it for <see cref="DeveloperHub.HubOfflineGraceDays"/> days (the admin panel tells the host). It ends by
    /// itself with the next confirmed contact.
    /// </summary>
    public static bool IsWaitingForConfirmation { get; private set; }

    /// <summary>Gets why the limits are what they are (the admin panel and the launcher tell the host).</summary>
    public static EntitlementReason Reason { get; private set; } = EntitlementReason.NoLicence;

    /// <summary>
    /// Starts sharing the places with the other programs of the folder: publishes this program's accounts now and every
    /// 30 seconds (a program that stopped is forgotten after two minutes). Without a shared database, nothing happens.
    /// </summary>
    public static void StartSharing()
    {
        if (ArenaShared.Current is null)
        {
            return;
        }

        var timer = new Timer(
            _ =>
            {
                try
                {
                    Publish();
                    SeasonLoginTracker.Current.RenewActive();
                    DeveloperHub.NotePlayers(TotalCount);
                }
                catch (Exception)
                {
                    // Never allow transient DB or metrics errors to escape a Timer callback.
                }
            },
            null,
            TimeSpan.Zero,
            TimeSpan.FromSeconds(30));
        if (Interlocked.CompareExchange(ref _heartbeat, timer, null) is not null)
        {
            timer.Dispose();
        }
    }

    /// <summary>
    /// Admits a login, unless the limit is reached. The place is freed when the player disconnects.
    /// </summary>
    /// <param name="player">The player which logs in.</param>
    /// <param name="loginName">The account's login name.</param>
    /// <returns><c>true</c>, if the player may log in.</returns>
    public static bool TryAdmit(Player? player, string loginName)
    {
        if (player is Offline.OfflinePlayer { Account.IsBot: true })
        {
            return true;
        }

        // A folder without a seat on this computer takes nobody, grace or not (the licence's folder limit).
        if (FolderSeat.IsBlocked)
        {
            return false;
        }

        var nowUtc = DateTime.UtcNow;
        var isDeveloperExempt = DeveloperHub.IsDeveloperMachineExempt(nowUtc);
        var effectiveMaximum = ReevaluateAndEnforceCore(nowUtc, out var query);
        var elsewhere = Elsewhere();
        lock (Sync)
        {
            // Every program counts together; an account already in (here or elsewhere) takes no extra place.
            var inGame = Admitted.Keys.Union(elsewhere, StringComparer.OrdinalIgnoreCase).Count();
            var alreadyIn = Admitted.ContainsKey(loginName) || elsewhere.Contains(loginName, StringComparer.OrdinalIgnoreCase);

            // Enforce player capacity immediately with no over-limit grace period (unless Hub-signed developer machine).
            if (!isDeveloperExempt && !alreadyIn && inGame >= effectiveMaximum)
            {
                return false;
            }

            // The security library decides for itself; both have to agree (unless Hub-signed developer machine).
            if (!isDeveloperExempt && !alreadyIn && query is not null && !EntitlementAuthority.Admits(query, inGame))
            {
                return false;
            }

            Admitted[loginName] = player;
            DeveloperHub.NotePlayers(alreadyIn ? inGame : inGame + 1);
        }

        PublishSoon();

        if (player is not null)
        {
            player.PlayerDisconnected += OnDisconnectedAsync;
        }

        return true;
    }

    /// <summary>
    /// Transfers a real logged-in player's active slot to the offline player sentinel so
    /// <c>/offlevel</c> and <c>/offtrade</c> sessions keep occupying the licensed slot until they shut down.
    /// </summary>
    /// <param name="realPlayer">The outgoing real player session.</param>
    /// <param name="offlinePlayer">The replacement offline player sentinel.</param>
    /// <param name="loginName">The account's login name.</param>
    public static void TransferToOffline(Player realPlayer, Player offlinePlayer, string loginName)
    {
        ArgumentNullException.ThrowIfNull(realPlayer);
        ArgumentNullException.ThrowIfNull(offlinePlayer);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        var transferred = false;
        lock (Sync)
        {
            if (PlaceOf(realPlayer) is { } place)
            {
                Admitted[place] = offlinePlayer;
                transferred = true;
            }
        }

        if (!transferred)
        {
            return;
        }

        realPlayer.PlayerDisconnected -= OnDisconnectedAsync;
        offlinePlayer.PlayerDisconnected += OnDisconnectedAsync;
        PublishSoon();
    }

    /// <summary>
    /// Releases a held slot if the specified player instance still owns it. Safe when a human reconnect
    /// already took over ownership of the account slot.
    /// </summary>
    /// <param name="player">The player instance exiting or failing initialization.</param>
    /// <param name="loginName">The account's login name.</param>
    public static void ReleaseSlot(Player player, string loginName)
    {
        ArgumentNullException.ThrowIfNull(player);
        player.PlayerDisconnected -= OnDisconnectedAsync;
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        var removed = false;
        lock (Sync)
        {
            if (PlaceOf(player) is { } place)
            {
                Admitted.Remove(place);
                removed = true;
            }
        }

        if (removed)
        {
            PublishSoon();
        }
    }

    /// <summary>
    /// Registers the runtime build integrity check and optional custom licence evaluator used to re-derive
    /// the player cap independently at startup, login, and weekly ticks.
    /// </summary>
    /// <param name="integrityStatusProvider">Returns the current build <see cref="IntegrityStatus"/>.</param>
    /// <param name="licenseEvaluator">Optional custom licence evaluator (primarily for tests).</param>
    public static void ConfigureBuildIntegrity(
        Func<IntegrityStatus> integrityStatusProvider,
        Func<byte[]?, DateOnly, PlayerLicense>? licenseEvaluator = null)
    {
        _integrityStatusProvider = integrityStatusProvider ?? throw new ArgumentNullException(nameof(integrityStatusProvider));
        if (licenseEvaluator is not null)
        {
            _licenseEvaluator = licenseEvaluator;
        }

        _hasVerificationContext = true;
    }

    /// <summary>
    /// Sets how the folder's licence file is read again. The programs of a folder (Season 6.3, Season 9, Arena, Classic) share the
    /// file, but only one of them receives its replacement from the hub: the others take it from here once their own copy no
    /// longer holds.
    /// </summary>
    /// <param name="reader">Reads the licence file; <c>null</c> when there is none.</param>
    /// <param name="wasUnreadable">Whether the file is there but couldn't be read at the start: it is tried again until it can.</param>
    public static void ConfigureLicenceReader(Func<byte[]?>? reader, bool wasUnreadable = false)
    {
        _wasLicenceUnreadable = wasUnreadable;
        _otherLicenceContent = null;
        _isLicenceFileGone = false;
        _licenceFileReader = reader;
        Volatile.Write(ref _nextLicenceReload, 0);
    }

    /// <summary>
    /// Stores raw signed licence bytes and applies the verified cap (or silently falls back to <see cref="DefaultMaximum"/>
    /// when binaries, signature, withdrawal state, or hub reachability fail validation).
    /// </summary>
    /// <param name="licenceBytes">The raw signed <c>license.hnmo</c> bytes, or <c>null</c>.</param>
    /// <param name="nowUtc">Optional UTC timestamp (for deterministic tests).</param>
    /// <returns>The derived effective player limit.</returns>
    public static int ApplyLicence(byte[]? licenceBytes, DateTime? nowUtc = null)
    {
        _licenceBytes = licenceBytes is { Length: > 0 } ? [.. licenceBytes] : null;
        if (_licenceBytes is not null)
        {
            _wasLicenceUnreadable = false;
            DeveloperHub.EndLicenceHold();
        }

        _hasVerificationContext = true;
        LicenceHighWaterStore.ClearReadCache();

        var now = nowUtc ?? DateTime.UtcNow;
        var limits = EvaluateSource(now);
        var (derived, licensee, hasEntitlement, isWaiting) = (limits.Maximum, limits.Licensee, limits.HasEntitlement, limits.IsWaiting);
        lock (LimitSync)
        {
            _derivedMaximum = derived;
            _maximum = derived;
        }

        HasVerifiedEntitlement = hasEntitlement;
        IsWaitingForConfirmation = isWaiting;
        Reason = limits.Reason;
        Licensee = hasEntitlement ? licensee : null;
        if (hasEntitlement && _licenceBytes is { } inUse)
        {
            DeveloperHub.RememberLicence(Encoding.UTF8.GetString(inUse));
        }

        var enforced = FolderSeat.IsBlocked ? 0 : BoundForHost(derived, hasEntitlement, limits.Reason);
        NotifyMaximumChanged(enforced);
        return enforced;
    }

    /// <summary>
    /// Independently re-derives the allowed player cap from build integrity, signed licence, withdrawal list,
    /// and hub unreachability past <see cref="DeveloperHub.HubOfflineGraceDays"/>, clamping any tampered in-memory value.
    /// </summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns>The effective player cap.</returns>
    public static int ReevaluateAndEnforce(DateTime nowUtc)
        => ReevaluateAndEnforceCore(nowUtc, out _);

    private static int ReevaluateAndEnforceCore(DateTime nowUtc, out EntitlementQuery? query)
    {
        var limits = EvaluateSource(nowUtc);
        var (derived, licensee, hasEntitlement, isWaiting) = (limits.Maximum, limits.Licensee, limits.HasEntitlement, limits.IsWaiting);
        query = limits.Query;
        int effective;
        bool isKept;
        lock (LimitSync)
        {
            var current = _maximum;
            effective = Bound(current, derived);
            isKept = _hasVerificationContext || current > DefaultMaximum;
            if (isKept)
            {
                if (effective == derived)
                {
                    _derivedMaximum = derived;
                }

                _maximum = effective;
            }
        }

        if (isKept)
        {
            HasVerifiedEntitlement = hasEntitlement;
            IsWaitingForConfirmation = isWaiting;
            Reason = limits.Reason;
            if (!hasEntitlement)
            {
                Licensee = null;
            }
            else if (Licensee is null)
            {
                Licensee = licensee;
            }
        }

        var effectiveCap = FolderSeat.IsBlocked ? 0 : BoundForHost(effective, hasEntitlement, limits.Reason);
        NotifyMaximumChanged(effectiveCap);

        // Without a seat the folder allows nobody; kept apart from the stored maximum, so a free seat gives it back.
        return effectiveCap;
    }

    /// <summary>
    /// The HNMO folders which may run at once on this computer while the HNMO developer's hub has the folder limit on:
    /// the valid licence's <c>folders</c>, and 1 without one (the free build too).
    /// </summary>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The folders allowed.</returns>
    public static int FoldersAllowed(DateTime nowUtc) => EvaluateSource(nowUtc).Folders;

    /// <summary>
    /// Clears verification state and restores defaults; for tests.
    /// </summary>
    internal static void ResetVerification()
    {
        _licenceBytes = null;
        _integrityStatusProvider = null;
        _licenseEvaluator = null;
        _boundLicenseEvaluator = null;
        _hasVerificationContext = false;
        ConfigureLicenceReader(null);
        LicenceHighWaterStore.ClearReadCache();
        lock (LimitSync)
        {
            _derivedMaximum = NoneDerived;
            _maximum = DefaultMaximum;
        }

        HasVerifiedEntitlement = false;
        IsWaitingForConfirmation = false;
        Reason = EntitlementReason.NoLicence;
        Licensee = null;
        NotifyMaximumChanged(FolderSeat.IsBlocked ? 0 : DefaultMaximum);
    }

    private static int ResolveEffectiveMaximum(DateTime nowUtc)
    {
        if (!FolderSeat.IsBlocked && DeveloperHub.IsDeveloperMachineExempt(nowUtc))
        {
            return int.MaxValue;
        }

        var limits = EvaluateSource(nowUtc);
        lock (LimitSync)
        {
            return FolderSeat.IsBlocked ? 0 : BoundForHost(Bound(_maximum, limits.Maximum), limits.HasEntitlement, limits.Reason);
        }
    }

    /// <summary>
    /// Applies the signed Hub limits for hosts without a paid licence:
    /// <see cref="HostFeatureRules.PlayerLimit"/> only ever lowers; <see cref="HostFeatureRules.ReferralPlayerCap"/>
    /// (separate signed field <c>referralPlayers</c>) raises ONLY an ordinary free linked host
    /// (<see cref="EntitlementReason.NoLicence"/> with no own lower limit below <see cref="DefaultMaximum"/>)
    /// up to at most 25. Missing, expired, invalid signatures, or <see cref="EntitlementReason.PackageChanged"/>
    /// never get raised.
    /// </summary>
    internal static int BoundForHost(int maximum, bool hasEntitlement, EntitlementReason reason = EntitlementReason.NoLicence)
        => BoundForHostWithRules(maximum, hasEntitlement, HostFeatureSource.Current(), reason);

    /// <summary>Pure helper tested directly for all Row 49 referral player limit edge cases.</summary>
    internal static int BoundForHostWithRules(
        int maximum,
        bool hasEntitlement,
        HostFeatureRules? rules,
        EntitlementReason reason = EntitlementReason.NoLicence)
    {
        if (hasEntitlement || rules is null)
        {
            return maximum;
        }

        var effective = rules.PlayerLimit is { } limit ? Math.Min(maximum, limit) : maximum;
        if (reason != EntitlementReason.NoLicence)
        {
            return effective;
        }

        // Never beat a lower limit the owner set on purpose (< DefaultMaximum).
        if (rules.PlayerLimit is { } explicitCap && explicitCap < DefaultMaximum)
        {
            return effective;
        }

        return rules.ReferralPlayerCap is { } referralCap ? Math.Max(effective, referralCap) : effective;
    }

    /// <summary>
    /// The limit in force. One that was derived here follows the licence in both directions, so it comes back by itself when the
    /// reason it fell for is over; any other value is only ever lowered to what the licence allows. Called under <see cref="LimitSync"/>.
    /// </summary>
    private static int Bound(int current, int derived)
    {
        if (!_hasVerificationContext && current <= DefaultMaximum)
        {
            return current;
        }

        return current == _derivedMaximum ? derived : Math.Min(current, derived);
    }

    /// <summary>
    /// The limits this program works out, compared with the answer of the security library. The stricter one counts; both come
    /// from the same rules, so they only differ when one of them was changed or the library is gone.
    /// </summary>
    private static SourceLimits EvaluateSource(DateTime nowUtc)
    {
        var known = EvaluateHere(nowUtc);
        if (known.Query is not { } query)
        {
            return known;
        }

        var answer = EntitlementAuthority.Evaluate(query);
        if (answer.IsLicensed || (!known.IsLicensed && answer.Reason != EntitlementReason.LibraryMissing))
        {
            return known with { Maximum = Math.Min(known.Maximum, answer.MaximumPlayers), Folders = Math.Min(known.Folders, answer.Folders) };
        }

        var isWaiting = answer.Reason == EntitlementReason.NotConfirmed && (known.HasEntitlement || known.IsWaiting);
        return known with
        {
            Reason = answer.Reason,
            Maximum = Math.Min(known.Maximum, answer.MaximumPlayers),
            Folders = Math.Min(known.Folders, answer.Folders),
            Licensee = null,
            HasEntitlement = false,
            IsWaiting = isWaiting,
        };
    }

    private static SourceLimits EvaluateHere(DateTime nowUtc)
    {
        if (!HnmoBuildStamp.IsValid())
        {
            return SourceLimits.Free(EntitlementReason.PackageChanged);
        }

        var integrity = _integrityStatusProvider?.Invoke() ?? IntegrityStatus.Ok;
        if (integrity is IntegrityStatus.SignatureInvalid or IntegrityStatus.ManifestInvalid or IntegrityStatus.FileMismatch)
        {
            // The library is one of the listed files: when it alone is gone, the host needs the hint about the virus scanner.
            return SourceLimits.Free(EntitlementAuthority.IsLibraryMissing ? EntitlementReason.LibraryMissing : EntitlementReason.PackageChanged);
        }

        var bytes = _licenceBytes ?? (DeveloperHub.LicenceFile is { Length: > 0 } text ? Encoding.UTF8.GetBytes(text) : null);
        if (_wasLicenceUnreadable)
        {
            bytes = TryReloadLicence([], DateOnly.FromDateTime(nowUtc)) is { } readNow ? readNow.Bytes : UnreadableLicence(nowUtc);
        }

        var query = new EntitlementQuery
        {
            Licence = bytes,
            MachineId = DeveloperHub.MachineId.Length > 0 ? DeveloperHub.MachineId : PlayerLicense.MachineId,
            LegacyMachineId = DeveloperHub.LegacyMachineId.Length > 0 ? DeveloperHub.LegacyMachineId : PlayerLicense.LegacyMachineId,
            Season = HnmoSeasonInstance.Current,
            Today = DateOnly.FromDateTime(nowUtc),
            Package = integrity == IntegrityStatus.Unsigned ? SecurityIntegrityStatus.Unsigned : SecurityIntegrityStatus.Ok,
        };

        // Tests check licences with keys of their own, which the library doesn't have.
        var isOwnCheck = (_licenseEvaluator is not null || _boundLicenseEvaluator is not null) && !EntitlementAuthority.IsAnsweredByTests;
        if (bytes is null or { Length: 0 })
        {
            // No licence = the free plan, also without internet. Never touch grace or high-water stores. What a host without a
            // linked account has of it is decided apart from the licence (HostFeatureSource).
            return SourceLimits.Free(_wasLicenceUnreadable && !_isLicenceFileGone ? EntitlementReason.LicenceUnreadable : EntitlementReason.NoLicence) with { Query = isOwnCheck ? null : query };
        }

        var today = DeveloperHub.LicenceDay(Encoding.UTF8.GetString(bytes), nowUtc);
        var license = (_licenseEvaluator ?? DefaultLicenseEvaluator)(bytes, today);
        if (!license.IsValid && TryReloadLicence(bytes, today) is { } renewed)
        {
            (bytes, license) = renewed;
        }

        var licenceText = Encoding.UTF8.GetString(bytes);
        var isNewComputerOverdue = false;
        var isKept = false;
        if (!license.IsValid && KeepOnNewComputer(license, licenceText, today, nowUtc) is { } kept)
        {
            (license, isNewComputerOverdue) = kept;
            isKept = true;
        }

        var isWithdrawn = license.IsValid && DeveloperHub.IsWithdrawn(licenceText);
        var isOverdue = license.IsValid && !isWithdrawn && (isNewComputerOverdue || DeveloperHub.IsPlanConfirmationOverdue(licenceText, nowUtc));
        query = query with
        {
            Licence = bytes,
            IsLegacyRetired = DeveloperHub.IsLegacyRetired(DeveloperHub.LicenceIdOf(licenceText)),
            Today = today,
            KeepsPlanOnNewComputer = isKept,
            IsWithdrawn = isWithdrawn,
            WithdrawalList = DeveloperHub.WithdrawalListAgainst(DeveloperHub.LicenceIdOf(licenceText)),
            IsConfirmationOverdue = isOverdue,
        };
        var reasonHere = license.IsValid
            ? isWithdrawn ? EntitlementReason.Withdrawn : isOverdue ? EntitlementReason.NotConfirmed : EntitlementReason.Licensed
            : isOwnCheck ? EntitlementReason.LicenceNotGenuine : EntitlementRules.Evaluate(query).Reason;
        var hasEntitlement = license.IsValid && !isWithdrawn && (license.MaximumPlayers > DefaultMaximum || license.HasCommercialAddonEntitlement);
        if (reasonHere != EntitlementReason.Licensed)
        {
            var isWaiting = reasonHere == EntitlementReason.NotConfirmed && hasEntitlement;
            return SourceLimits.Free(reasonHere) with { IsWaiting = isWaiting, Query = isOwnCheck ? null : query };
        }

        return new SourceLimits(
            EntitlementReason.Licensed,
            Math.Max(1, license.MaximumPlayers),
            license.Licensee,
            Math.Clamp(license.Folders, PlayerLicense.DefaultFolders, PlayerLicense.MaximumFolders),
            hasEntitlement,
            false,
            isOwnCheck ? null : query);
    }

    /// <summary>
    /// A genuine licence bound to another computer id, in a folder whose plan the hub confirmed before: the system was reinstalled.
    /// The plan stays on for <see cref="DeveloperHub.HubOfflineGraceDays"/> days, in which the host confirms this computer on the hub,
    /// and after that for good, also while the replacement licence hasn't arrived.
    /// </summary>
    /// <param name="license">The result of the check for this computer.</param>
    /// <param name="licenceText">The licence file's text.</param>
    /// <param name="today">The day its end is compared with.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The licence as on the computer it is bound to and whether the days are over; <c>null</c> when it isn't such a case.</returns>
    public static (PlayerLicense License, bool IsOverdue)? KeepOnNewComputer(PlayerLicense license, string licenceText, DateOnly today, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(license);
        if (license.OtherMachine is not { Length: > 0 } boundTo || DeveloperHub.NewComputerSince(licenceText, nowUtc) is not { } since)
        {
            return null;
        }

        var bytes = Encoding.UTF8.GetBytes(licenceText);
        var there = _boundLicenseEvaluator?.Invoke(bytes, today, boundTo) ?? PlayerLicense.CheckWithEmbeddedKeys(bytes, boundTo, today);
        return there.IsValid
            ? (there, DeveloperHub.SteadyNow(nowUtc) - since >= TimeSpan.FromDays(DeveloperHub.HubOfflineGraceDays) && !DeveloperHub.IsComputerConfirmed(licenceText))
            : null;
    }

    /// <summary>For tests: how a licence is checked for the computer id it is bound to.</summary>
    /// <param name="evaluator">The check, or <c>null</c> for the embedded keys.</param>
    internal static void SetBoundLicenseEvaluatorForTests(Func<byte[]?, DateOnly, string, PlayerLicense>? evaluator) => _boundLicenseEvaluator = evaluator;

    /// <summary>Gets a value indicating whether the licence file is there, but another program has held it since the start.</summary>
    public static bool IsLicenceFileHeld => _wasLicenceUnreadable && !_isLicenceFileGone && _otherLicenceContent is null;

    /// <summary>Gets until when the plan stays on although the licence file can't be read (UTC); <c>null</c> when that isn't so.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The end of the hours.</returns>
    public static DateTime? LicenceHeldUntil(DateTime nowUtc)
        => HasVerifiedEntitlement && IsLicenceFileHeld
            ? DeveloperHub.HeldLicence(nowUtc)?.UntilUtc
            : null;

    /// <summary>What counts while the licence file couldn't be read since the start: what a later try found, otherwise the last copy.</summary>
    private static byte[]? UnreadableLicence(DateTime nowUtc)
    {
        if (_isLicenceFileGone)
        {
            return null;
        }

        return _otherLicenceContent ?? (DeveloperHub.HeldLicence(nowUtc) is { } held ? Encoding.UTF8.GetBytes(held.Licence) : null);
    }

    /// <summary>
    /// Reads the folder's licence file again (at most every 30 seconds) when the copy in memory no longer holds, and takes a newer
    /// revision of the same licence from it.
    /// </summary>
    private static (byte[] Bytes, PlayerLicense License)? TryReloadLicence(byte[] current, DateOnly today)
    {
        var tick = Environment.TickCount64;
        if (_licenceFileReader is not { } reader || tick < Volatile.Read(ref _nextLicenceReload))
        {
            return null;
        }

        Volatile.Write(ref _nextLicenceReload, tick + (long)LicenceReloadInterval.TotalMilliseconds);
        try
        {
            var content = reader();
            _isLicenceFileGone = content is null;
            if (content is not { Length: > 0 } bytes)
            {
                return null;
            }

            var (currentText, text) = (Encoding.UTF8.GetString(current), Encoding.UTF8.GetString(bytes));
            if (current.Length > 0
                && (DeveloperHub.LicenceIdOf(text) is not { } id || id != DeveloperHub.LicenceIdOf(currentText) || !DeveloperHub.MayReplace(currentText, text)))
            {
                return null;
            }

            var license = (_licenseEvaluator ?? DefaultLicenseEvaluator)(bytes, today);
            if (!license.IsValid)
            {
                // It counts as it is, but is read again: it may be half written.
                _otherLicenceContent = bytes;
                return null;
            }

            _licenceBytes = bytes;
            _wasLicenceUnreadable = false;
            _otherLicenceContent = null;
            DeveloperHub.LicenceFile = text;
            if (license.MaximumPlayers > DefaultMaximum || license.HasCommercialAddonEntitlement)
            {
                DeveloperHub.RememberLicence(text);
            }

            DeveloperHub.EndLicenceHold();
            return (bytes, license);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Being replaced right now, or not readable: tried again later.
            return null;
        }
    }

    /// <summary>Whether a licence is genuine, for this computer and not over.</summary>
    /// <param name="licence">The licence's text as bytes.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns><c>true</c>, if it can be used here.</returns>
    internal static bool IsUsableHere(byte[] licence, DateTime nowUtc)
        => (_licenseEvaluator ?? DefaultLicenseEvaluator)(licence, DeveloperHub.LicenceDay(Encoding.UTF8.GetString(licence), nowUtc)).IsValid;

    private static PlayerLicense DefaultLicenseEvaluator(byte[]? bytes, DateOnly today)
    {
        var licenceId = bytes is { Length: > 0 } ? DeveloperHub.LicenceIdOf(Encoding.UTF8.GetString(bytes)) : null;
        return PlayerLicense.CheckWithEmbeddedKeys(
            bytes,
            DeveloperHub.MachineId.Length > 0 ? DeveloperHub.MachineId : PlayerLicense.MachineId,
            today,
            DeveloperHub.LegacyMachineId.Length > 0 ? DeveloperHub.LegacyMachineId : PlayerLicense.LegacyMachineId,
            season: null,
            legacyRetired: DeveloperHub.IsLegacyRetired(licenceId));
    }

    /// <summary>
    /// Frees all places; for tests.
    /// </summary>
    internal static void Reset()
    {
        lock (Sync)
        {
            Admitted.Clear();
        }

        lock (ElsewhereSync)
        {
            _elsewhereReadUtc = DateTime.MinValue;
            _elsewhere = [];
        }
    }

    /// <summary>The accounts holding a place in the other programs (read from the shared database at most every 3 seconds).</summary>
    private static IReadOnlyCollection<string> Elsewhere()
    {
        if (ArenaShared.Current is not { } shared)
        {
            return [];
        }

        lock (ElsewhereSync)
        {
            if (DateTime.UtcNow - _elsewhereReadUtc < TimeSpan.FromSeconds(3))
            {
                return _elsewhere;
            }

            try
            {
                _elsewhere = shared.LicensedElsewhere(HnmoSeasonInstance.Current);
            }
            catch (Exception)
            {
                // The shared database can't be reached now: this program counts alone until it can.
                _elsewhere = [];
            }

            _elsewhereReadUtc = DateTime.UtcNow;
            return _elsewhere;
        }
    }

    /// <summary>Publishes this program's accounts soon (after a login or a logout), one publication at a time.</summary>
    private static void PublishSoon()
    {
        if (ArenaShared.Current is null)
        {
            return;
        }

        Interlocked.Exchange(ref _publishAgain, 1);
        if (Interlocked.Exchange(ref _publishing, 1) == 0)
        {
            _ = DetachedTask.Run(() =>
            {
                try
                {
                    while (true)
                    {
                        while (Interlocked.Exchange(ref _publishAgain, 0) == 1)
                        {
                            Publish();
                        }

                        Interlocked.Exchange(ref _publishing, 0);
                        if (Volatile.Read(ref _publishAgain) == 0 || Interlocked.Exchange(ref _publishing, 1) != 0)
                        {
                            break;
                        }
                    }
                }
                catch (Exception)
                {
                    Interlocked.Exchange(ref _publishing, 0);
                }
            });
        }
    }

    private static void Publish()
    {
        if (ArenaShared.Current is not { } shared)
        {
            return;
        }

        List<string> logins;
        lock (Sync)
        {
            logins = Admitted.Keys.ToList();
        }

        try
        {
            shared.PublishLicensed(HnmoSeasonInstance.Current, logins);
        }
        catch (Exception)
        {
            // The shared database can't be reached now: the next heartbeat tries again.
        }
    }

    private static ValueTask OnDisconnectedAsync(Player player)
    {
        player.PlayerDisconnected -= OnDisconnectedAsync;
        lock (Sync)
        {
            foreach (var (name, admitted) in Admitted.ToList())
            {
                // Only the player which holds the place frees it (a newer login of the account keeps it).
                if (ReferenceEquals(admitted, player))
                {
                    Admitted.Remove(name);
                }
            }
        }

        PublishSoon();
        return ValueTask.CompletedTask;
    }

    /// <summary>The name of the place a player holds: the login name, or the own name of a template account's session.</summary>
    private static string? PlaceOf(Player player) =>
        Admitted.Where(entry => ReferenceEquals(entry.Value, player)).Select(entry => entry.Key).FirstOrDefault();

    private static void NotifyMaximumChanged(int effectiveCap)
    {
        var previous = Interlocked.Exchange(ref _lastNotifiedMaximum, effectiveCap);
        if (previous != effectiveCap)
        {
            MaximumChanged?.Invoke(effectiveCap);
        }
    }

    /// <summary>The limits and why.</summary>
    private sealed record SourceLimits(EntitlementReason Reason, int Maximum, string? Licensee, int Folders, bool HasEntitlement, bool IsWaiting, EntitlementQuery? Query)
    {
        public bool IsLicensed => this.Reason == EntitlementReason.Licensed;

        public static SourceLimits Free(EntitlementReason reason) => new(reason, DefaultMaximum, null, PlayerLicense.DefaultFolders, false, false, null);
    }
}
