// <copyright file="DeveloperHub.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>
/// The HNMO developer's hub (owner's choice, 2026-11-20): a server asks it for a licence (and fetches the licence the
/// developer issues with a one-time secret only it knows), and sends it a weekly report with the bug reports its owner
/// forwarded. A licensed server is known by its signed licence file and its machine id; no player login or e-mail is sent.
/// The weekly answer says whether the licence was withdrawn. Once, at the first setup, it sends the host's system and game,
/// and the hub keeps the IP it came from with it. All of it is sent silently: the host isn't told or reminded (owner,
/// 2026-11-21); the host's name and contact come from a licence request.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>The hub's address unless <c>HNMO_DEVELOPER_HUB</c> names another.</summary>
    public const string DefaultUrl = HNMO.Interfaces.DeveloperHubAddress.Default;

    /// <summary>The days between two weekly reports (the hub takes one in six days).</summary>
    public const int WeeklyDays = 7;

    /// <summary>Default hours between <c>/api/bugs</c> sends before the hub specifies <c>reports.bugHours</c>.</summary>
    public const int DefaultBugHours = 24;

    /// <summary>Default maximum bugs per <c>/api/bugs</c> send before the hub specifies <c>reports.bugsPerDay</c>.</summary>
    public const int DefaultBugsPerDay = 20;

    /// <summary>The days more players than allowed may play once the limit was first passed (owner, 2026-11-20).</summary>
    public const int GraceDays = 7;

    /// <summary>
    /// The days the hub may stay unreachable (or switched off) before hub-dependent paid features fall back
    /// to the free limits (owner H1, 2026-12-20: 14 days). Free features are never affected.
    /// </summary>
    public const int HubOfflineGraceDays = 14;

    /// <summary>The hub's error when the automatic error credential doesn't match this computer.</summary>
    private const string AutomaticCredentialRefused = "automatic report credential";

    private static readonly HttpClient DefaultClient = new() { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly HttpClient AutoErrorClient = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(30) };
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly Lock StateLock = new();
    private static readonly Dictionary<string, (IReadOnlyList<string> GlobalDisable, IReadOnlyList<string> DisabledFeatures)> LastVerifiedKillsByStore = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, PersistedPolicySnapshot> LastVerifiedPoliciesByStore = new(StringComparer.OrdinalIgnoreCase);
    private static int _peakPlayers;
    private static int _errors;
    private static DeveloperHubState? _memoryState;
    private static (string File, string Text)? _lastGoodState;
    private static byte[]? _testFeaturePolicyPublicKeyPem;
    private static long _policyCacheEpoch;
    private static CachedFeaturePolicyEvaluation? _cachedFeaturePolicy;

    /// <summary>Occurs outside internal state locks when a newly verified <c>featurePolicy</c> updates runtime feature gates or kill-switches.</summary>
    public static event EventHandler<HNMO.Integrity.EffectiveFeaturePolicyState>? FeaturePolicyChanged;

    /// <summary>Gets the hub's address (empty: sending is off).</summary>
    public static string Url => HNMO.Interfaces.DeveloperHubAddress.Url;

    /// <summary>Gets or sets this folder's licence file as text (set at start and when a licence is saved), if any.</summary>
    public static string? LicenceFile { get; set; }

    /// <summary>Gets a value indicating whether this is one of the HNMO developer's test machines (<c>HNMO_TEST_HOST=1</c>).</summary>
    public static bool IsTestHost => Environment.GetEnvironmentVariable("HNMO_TEST_HOST") is "1" or "true";

    /// <summary>Gets or sets this computer's id (the one a licence is bound to).</summary>
    public static string MachineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the id earlier HNMO versions used for this computer (the computer name's hash).</summary>
    public static string LegacyMachineId { get; set; } = string.Empty;

    /// <summary>Gets or sets the file check's result: ok, modified, unsigned or unknown.</summary>
    public static string Integrity { get; set; } = "unknown";

    /// <summary>Gets or sets a value indicating whether credit-tagged integrity files were tampered with.</summary>
    public static bool CreditTamperDetected { get; set; }

    /// <summary>Gets or sets the comma-separated list of tampered credit-tagged files reported by the integrity check.</summary>
    public static string CreditTamperFiles { get; set; } = string.Empty;

    /// <summary>Gets or sets the file the hub's state is kept in (<c>save/developer-hub.json</c>); none: in memory only.</summary>
    public static string? StateFile { get; set; }

    /// <summary>
    /// Gets or sets this folder's code (<see cref="HNMO.Interfaces.FolderIdentity"/>), sent as <c>folder</c> with the weekly
    /// and the setup report; empty: not sent.
    /// </summary>
    public static string FolderCode { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets this folder's code as versions up to 1.0.5 made it (<see cref="HNMO.Interfaces.FolderIdentity.LegacyCodeOf"/>),
    /// sent as <c>legacyFolder</c> beside <see cref="FolderCode"/> so the hub takes the folder's old entry over; empty: not sent.
    /// </summary>
    public static string LegacyFolderCode { get; set; } = string.Empty;

    /// <summary>Gets the HNMO version.</summary>
    public static string Version =>
        typeof(DeveloperHub).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0]
        ?? typeof(DeveloperHub).Assembly.GetName().Version?.ToString() ?? "unknown";

    static DeveloperHub()
    {
        HNMO.Interfaces.ServerIncidentTelemetry.SuppressForDeveloperMachine = IsDeveloperMachineExempt;
    }

    /// <summary>Notes the players in the game now, for the most at once since the last weekly report.</summary>
    /// <param name="count">The players now.</param>
    public static void NotePlayers(int count)
    {
        if (IsDeveloperMachineExempt())
        {
            return;
        }

        int seen;
        do
        {
            seen = Volatile.Read(ref _peakPlayers);
            if (count <= seen)
            {
                return;
            }
        }
        while (Interlocked.CompareExchange(ref _peakPlayers, count, seen) != seen);
    }

    /// <summary>Counts an error of the log (Error and Fatal), for the weekly report.</summary>
    public static void CountError() => Interlocked.Increment(ref _errors);

    /// <summary>Takes the errors counted since the last call.</summary>
    /// <returns>The count.</returns>
    public static int TakeErrors() => Interlocked.Exchange(ref _errors, 0);

    /// <summary>Takes the most players at once since the last call, starting again from the players now.</summary>
    /// <param name="now">The players now.</param>
    /// <returns>The most at once.</returns>
    public static int TakePeak(int now) => Math.Max(now, Interlocked.Exchange(ref _peakPlayers, now));

    /// <summary>Reads the saved state.</summary>
    /// <returns>The state.</returns>
    public static DeveloperHubState ReadState()
    {
        TryReadState(out var state, out _);
        return state;
    }

    /// <summary>Reads the saved state; says when the file exists but couldn't be read right now.</summary>
    /// <param name="state">The state; when it couldn't be read or is damaged, the last one this program read or wrote (else empty).</param>
    /// <param name="isCorrupt"><c>true</c> when the file exists on disk and contains malformed JSON.</param>
    /// <returns><c>false</c>, if the file couldn't be read (locked, no permission): its content is not known.</returns>
    private static bool TryReadState(out DeveloperHubState state, out bool isCorrupt)
    {
        isCorrupt = false;
        lock (StateLock)
        {
            if (StateFile is null)
            {
                // No file (tests, a server without a save folder): the state lives as long as the program.
                state = _memoryState ??= new DeveloperHubState();
                return true;
            }

            try
            {
                if (!File.Exists(StateFile))
                {
                    LastVerifiedKillsByStore.Remove(StateKeyOf(StateFile));
                    _lastGoodState = null;
                    state = new DeveloperHubState();
                    return true;
                }

                var text = File.ReadAllText(StateFile);
                state = JsonSerializer.Deserialize<DeveloperHubState>(text) ?? new DeveloperHubState();
                _lastGoodState = (StateFile, text);
                return true;
            }
            catch (JsonException)
            {
                isCorrupt = true;
                state = LastGoodState(StateFile);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Briefly locked by another program of the folder, or not readable: never a crash, and never a reason
                // to write an empty state over what is really there (see ChangeState).
                state = LastGoodState(StateFile);
                return false;
            }
        }
    }

    private static DeveloperHubState LastGoodState(string file)
        => _lastGoodState is { } last && last.File == file
            ? JsonSerializer.Deserialize<DeveloperHubState>(last.Text) ?? new DeveloperHubState()
            : new DeveloperHubState();

    /// <summary>
    /// Changes the saved state. The file is read and written under its lock (<see cref="HNMO.Interfaces.SharedStateFile"/>),
    /// which the folder's other programs (the other seasons, the launcher) take too, so none of them loses another's change.
    /// </summary>
    /// <param name="change">The change.</param>
    /// <returns>The state after it.</returns>
    public static DeveloperHubState ChangeState(Action<DeveloperHubState> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        DeveloperHubState state;
        bool policyUpdated;
        lock (StateLock)
        {
            var file = StateFile;
            using var fileLock = file is null ? null : HNMO.Interfaces.SharedStateFile.Lock(file);
            var readable = TryReadState(out state, out var isCorrupt);
            var prevRev = state.FeaturePolicyRevision;
            var prevIssued = state.FeaturePolicyIssuedAtUtc;
            var prevPolicyJson = state.FeaturePolicy?.ToJsonString();
            change(state);
            policyUpdated = state.FeaturePolicyRevision != prevRev
                || !string.Equals(state.FeaturePolicyIssuedAtUtc, prevIssued, StringComparison.Ordinal)
                || !string.Equals(state.FeaturePolicy?.ToJsonString(), prevPolicyJson, StringComparison.Ordinal);
            if (file is not null && readable)
            {
                if (isCorrupt)
                {
                    HNMO.Interfaces.SharedStateFile.KeepDamagedCopy(file);
                }

                var text = JsonSerializer.Serialize(state, JsonOptions);
                HNMO.Interfaces.SharedStateFile.Replace(file, text);
                _lastGoodState = (file, text);
            }

            if (policyUpdated)
            {
                RememberVerifiedKillsLocked(file, state);
            }

            Interlocked.Increment(ref _policyCacheEpoch);
            _cachedFeaturePolicy = null;
        }

        if (policyUpdated)
        {
            FeaturePolicyChanged?.Invoke(null, EvaluateFeaturePolicy());
        }

        HostFeatureSource.Invalidate();
        return state;
    }

    /// <summary>
    /// Over-limit grace is retired: always returns <see langword="false"/> so capacity limits apply immediately.
    /// </summary>
    /// <param name="nowUtc">The time.</param>
    /// <returns>Always <see langword="false"/>.</returns>
    public static bool AllowOverLimit(DateTime nowUtc)
    {
        _ = nowUtc;
        return false;
    }

    /// <summary>Ends the grace (a valid licence was applied).</summary>
    public static void ClearGrace()
    {
        if (ReadState().GraceStartedUtc is not null)
        {
            ChangeState(s => s.GraceStartedUtc = null);
        }
    }

    /// <summary>
    /// Gets a value indicating whether the HNMO developer's hub has been unreachable without any response
    /// (or disabled via <c>HNMO_DEVELOPER_HUB=off</c>) for at least <see cref="HubOfflineGraceDays"/>.
    /// </summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns><c>true</c> if unreachability has persisted past <see cref="HubOfflineGraceDays"/>.</returns>
    public static bool IsHubUnreachablePastGrace(DateTime nowUtc)
    {
        // "Hub off" is treated like unreachable for Hub-dependent rules (does not affect free update checks).
        var state = NoteHubSwitchedOff(ReadState(), nowUtc);
        return state.FirstHubUnreachableUtc is { } firstUnreachable && nowUtc >= firstUnreachable.AddDays(HubOfflineGraceDays);
    }

    /// <summary>
    /// Gets a value indicating whether this computer carries a verified, active Hub-signed developer-machine
    /// exemption from the folder limit (<c>developerMachine: true</c> and <c>folderLimitEnforced: false</c>)
    /// while the Hub is enabled and reachable. Uses the shared live-clock feature-policy cache.
    /// Environment variables such as <c>HNMO_TEST_HOST</c> or <c>HNMO_DEV_SKIP_FOLDER_SEAT</c> are ignored.
    /// </summary>
    /// <returns><c>true</c> only when a verified, non-expired policy for this machine exempts it.</returns>
    public static bool IsDeveloperMachineExempt()
        => EvaluateFolderLimit().DeveloperMachineExempt;

    /// <summary>
    /// Gets a value indicating whether this computer carries a verified, active Hub-signed developer-machine
    /// exemption from the folder limit (<c>developerMachine: true</c> and <c>folderLimitEnforced: false</c>)
    /// while the Hub is enabled and reachable. Environment variables such as <c>HNMO_TEST_HOST</c> or
    /// <c>HNMO_DEV_SKIP_FOLDER_SEAT</c> are ignored.
    /// </summary>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <returns><c>true</c> only when a verified, non-expired policy for this machine exempts it.</returns>
    public static bool IsDeveloperMachineExempt(DateTime nowUtc)
        => EvaluateFolderLimit(nowUtc).DeveloperMachineExempt;

    private static bool IsDeveloperMachineExempt(HNMO.Integrity.EffectiveFeaturePolicyState policy)
        => policy.IsVerified && policy.DeveloperMachine == true && policy.FolderLimitEnforced == false;

    /// <summary>
    /// Gets a value indicating whether the folder limit holds (default ON: 1 folder on the free tier,
    /// <c>1 + addFolders</c> with a valid signed licence). Only a verified Hub-signed feature policy
    /// explicitly setting <c>folderLimitEnforced: false</c> while the Hub is enabled and reachable relaxes it.
    /// Uses the shared live-clock feature-policy cache.
    /// </summary>
    /// <returns><c>true</c>, if the limit holds.</returns>
    public static bool FolderLimitEnforced()
        => EvaluateFolderLimit().FolderLimitEnforced;

    /// <summary>
    /// Gets a value indicating whether the folder limit holds (default ON: 1 folder on the free tier,
    /// <c>1 + addFolders</c> with a valid signed licence). Only a verified Hub-signed feature policy
    /// explicitly setting <c>folderLimitEnforced: false</c> while the Hub is enabled and reachable relaxes it.
    /// </summary>
    /// <param name="nowUtc">The time.</param>
    /// <returns><c>true</c>, if the limit holds.</returns>
    public static bool FolderLimitEnforced(DateTime nowUtc)
        => EvaluateFolderLimit(nowUtc).FolderLimitEnforced;

    /// <summary>Evaluates folder-limit enforcement and developer-machine exemption from a single live-clock policy evaluation.</summary>
    /// <returns>The combined enforcement and exemption flags.</returns>
    internal static (bool FolderLimitEnforced, bool DeveloperMachineExempt) EvaluateFolderLimit()
        => EvaluateFolderLimitCore(DateTime.UtcNow, useLiveCache: true);

    /// <summary>Evaluates folder-limit enforcement and developer-machine exemption from a single policy evaluation at <paramref name="nowUtc"/>.</summary>
    /// <param name="nowUtc">The UTC timestamp to evaluate at.</param>
    /// <returns>The combined enforcement and exemption flags.</returns>
    internal static (bool FolderLimitEnforced, bool DeveloperMachineExempt) EvaluateFolderLimit(DateTime nowUtc)
        => EvaluateFolderLimitCore(nowUtc, useLiveCache: false);

    private static (bool FolderLimitEnforced, bool DeveloperMachineExempt) EvaluateFolderLimitCore(DateTime nowUtc, bool useLiveCache)
    {
        if (Url.Length == 0 || IsHubUnreachablePastGrace(nowUtc))
        {
            return (true, false);
        }

        var policy = useLiveCache ? EvaluateFeaturePolicy() : EvaluateFeaturePolicy(nowUtc);
        var exempt = IsDeveloperMachineExempt(policy);
        var enforced = !exempt && !(policy.IsVerified && policy.FolderLimitEnforced == false);
        return (enforced, exempt);
    }

    /// <summary>Keeps the hub's folder limit switch from a JSON object response (ignores empty or non-object bodies).</summary>
    /// <param name="answer">The answer.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="trustedServerUtc">Optional Hub HTTP response <c>Date</c> timestamp.</param>
    internal static void RememberFolderLimits(JsonNode? answer, DateTime nowUtc, DateTimeOffset? trustedServerUtc = null)
    {
        if (answer is not JsonObject)
        {
            return;
        }

        ChangeState(s =>
        {
            s.FolderLimits = new HNMO.Interfaces.HubFolderLimits
            {
                Enforce = HNMO.Interfaces.HubFolderLimits.EnforceOf(answer),
                ReceivedUtc = nowUtc,
            };
            ApplyFeaturePolicy(s, answer, nowUtc, trustedServerUtc);
        });
    }

    /// <summary>Applies a signed <c>featurePolicy</c> from a Hub response if valid and not replayed or clock-rolled-back.</summary>
    /// <param name="state">State object being mutated inside <see cref="ChangeState"/>.</param>
    /// <param name="answer">Parsed Hub response JSON.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="trustedServerUtc">Optional Hub HTTP response <c>Date</c> header timestamp.</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    internal static void ApplyFeaturePolicy(DeveloperHubState state, JsonNode? answer, DateTime nowUtc, DateTimeOffset? trustedServerUtc = null, byte[]? overridePublicKeyPem = null)
    {
        var nowOffset = new DateTimeOffset(DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc), TimeSpan.Zero);
        var keyPem = overridePublicKeyPem ?? Volatile.Read(ref _testFeaturePolicyPublicKeyPem);
        var applied = HNMO.Integrity.SignedFeaturePolicyEvaluator.TryProcessHubResponse(
            answer,
            MachineId,
            LegacyMachineId,
            nowOffset,
            state.FeaturePolicyRevision,
            state.FeaturePolicyIssuedAtUtc,
            state.FeaturePolicyClockHighWaterUtc,
            out var acceptedPolicy,
            out var acceptedClaims,
            out var acceptedRevision,
            out var acceptedIssuedAtIso,
            out var nextClockHighWaterIso,
            out var acceptedReceivedIso,
            overridePublicKeyPem: keyPem,
            trustedServerUtc: trustedServerUtc);
        if (applied)
        {
            state.FeaturePolicy = acceptedPolicy;
            state.FeaturePolicyRevision = acceptedRevision;
            state.FeaturePolicyIssuedAtUtc = acceptedIssuedAtIso;
            state.FeaturePolicyReceivedUtc = acceptedReceivedIso;
            state.LastVerifiedGlobalDisable = acceptedClaims is not null ? [.. acceptedClaims.GlobalDisable] : [];
            state.LastVerifiedDisabledFeatures = acceptedClaims is not null ? [.. acceptedClaims.DisabledFeatures] : [];
            state.LastVerifiedSeasonSwitches = acceptedClaims?.SeasonSwitches is { Count: > 0 } acceptedSwitches
                ? [.. acceptedSwitches]
                : [];
        }

        if (nextClockHighWaterIso is not null)
        {
            state.FeaturePolicyClockHighWaterUtc = nextClockHighWaterIso;
        }

        if (applied && !StateLock.IsHeldByCurrentThread)
        {
            lock (StateLock)
            {
                RememberVerifiedKillsLocked(StateFile, state, acceptedClaims?.SeasonSwitches ?? []);
                Interlocked.Increment(ref _policyCacheEpoch);
                _cachedFeaturePolicy = null;
            }

            if (acceptedClaims is not null)
            {
                var effective = HNMO.Integrity.SignedFeaturePolicyEvaluator.ToEffectiveState(
                    new HNMO.Security.Core.FeaturePolicyValidationResult(
                        HNMO.Security.Core.FeaturePolicyStatus.Valid,
                        true,
                        $"Signed feature policy revision {acceptedClaims.Revision} verified.",
                        acceptedClaims));
                FeaturePolicyChanged?.Invoke(null, effective);
            }
        }
    }

    /// <summary>Returns whether a catalog/commercial feature is currently allowed by the persisted signed Hub policy (all non-valid/missing/expired/tampered policies keep gates off while retaining verified kill-switches).</summary>
    /// <param name="featureId">Feature identifier (for example <c>scale-bots</c> or <c>payments-vip</c>).</param>
    /// <param name="nowUtc">Current UTC timestamp (optional, defaults to <see cref="DateTime.UtcNow"/>).</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    /// <returns><see langword="true"/> when allowed.</returns>
    public static bool IsFeatureAllowed(string? featureId, DateTime? nowUtc = null, byte[]? overridePublicKeyPem = null)
        => EvaluateFeaturePolicy(nowUtc, overridePublicKeyPem).IsFeatureAllowed(featureId);

    /// <summary>Evaluates the persisted signed feature policy safely across valid, expired, missing, and tampered states.</summary>
    /// <param name="nowUtc">Current UTC timestamp (optional, defaults to <see cref="DateTime.UtcNow"/>).</param>
    /// <param name="overridePublicKeyPem">Optional public key override for tests.</param>
    /// <returns>Safe non-throwing runtime policy state.</returns>
    public static HNMO.Integrity.EffectiveFeaturePolicyState EvaluateFeaturePolicy(DateTime? nowUtc = null, byte[]? overridePublicKeyPem = null)
    {
        var useSharedCache = nowUtc is null && overridePublicKeyPem is null;
        var utc = DateTime.SpecifyKind(nowUtc ?? DateTime.UtcNow, DateTimeKind.Utc);
        var utcOffset = new DateTimeOffset(utc, TimeSpan.Zero);
        var overridePem = overridePublicKeyPem ?? Volatile.Read(ref _testFeaturePolicyPublicKeyPem);

        DeveloperHubState state;
        bool isCorrupt = false;
        (IReadOnlyList<string> GlobalDisable, IReadOnlyList<string> DisabledFeatures) cachedKills;
        IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry>? cachedSeasonSwitches = null;
        string? file;
        string machineId;
        string legacyMachineId;
        long epochBefore;
        bool fileExists = false;
        byte[]? fileBytes = null;
        bool fileReadSucceeded = false;

        lock (StateLock)
        {
            file = StateFile;
            machineId = MachineId;
            legacyMachineId = LegacyMachineId;
            epochBefore = Volatile.Read(ref _policyCacheEpoch);

            if (file is null)
            {
                if (useSharedCache
                    && _cachedFeaturePolicy is { StateFile: null } cached
                    && cached.Epoch == epochBefore
                    && utcOffset <= cached.ValidUntilUtc
                    && string.Equals(cached.MachineId, machineId, StringComparison.Ordinal)
                    && string.Equals(cached.LegacyMachineId, legacyMachineId, StringComparison.Ordinal)
                    && ReferenceEquals(cached.TestKeyPem, overridePem))
                {
                    return cached.State;
                }

                state = _memoryState ??= new DeveloperHubState();
            }
            else
            {
                if (useSharedCache
                    && _cachedFeaturePolicy is { } fastCached
                    && fastCached.Epoch == epochBefore
                    && utcOffset <= fastCached.ValidUntilUtc
                    && (Environment.TickCount64 - fastCached.CachedAtTickMs) < 1000
                    && string.Equals(fastCached.StateFile, file, StringComparison.Ordinal)
                    && string.Equals(fastCached.MachineId, machineId, StringComparison.Ordinal)
                    && string.Equals(fastCached.LegacyMachineId, legacyMachineId, StringComparison.Ordinal)
                    && ReferenceEquals(fastCached.TestKeyPem, overridePem))
                {
                    return fastCached.State;
                }

                try
                {
                    fileExists = File.Exists(file);
                    if (fileExists)
                    {
                        fileBytes = File.ReadAllBytes(file);
                    }

                    fileReadSucceeded = true;
                    if (useSharedCache
                        && _cachedFeaturePolicy is { } cached
                        && cached.Epoch == epochBefore
                        && utcOffset <= cached.ValidUntilUtc
                        && string.Equals(cached.StateFile, file, StringComparison.Ordinal)
                        && cached.FileExists == fileExists
                        && (!fileExists || (cached.FileBytes is not null && fileBytes.AsSpan().SequenceEqual(cached.FileBytes)))
                        && string.Equals(cached.MachineId, machineId, StringComparison.Ordinal)
                        && string.Equals(cached.LegacyMachineId, legacyMachineId, StringComparison.Ordinal)
                        && ReferenceEquals(cached.TestKeyPem, overridePem))
                    {
                        return cached.State;
                    }

                    if (!fileExists)
                    {
                        state = new DeveloperHubState();
                    }
                    else
                    {
                        try
                        {
                            ReadOnlySpan<byte> utf8 = fileBytes;
                            if (utf8.StartsWith("\xEF\xBB\xBF"u8))
                            {
                                utf8 = utf8[3..];
                            }

                            state = JsonSerializer.Deserialize<DeveloperHubState>(utf8) ?? new DeveloperHubState();
                        }
                        catch (JsonException)
                        {
                            isCorrupt = true;
                            state = new DeveloperHubState();
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    fileReadSucceeded = false;
                    if (useSharedCache
                        && _cachedFeaturePolicy is { } cached
                        && cached.Epoch == epochBefore
                        && utcOffset <= cached.ValidUntilUtc
                        && string.Equals(cached.StateFile, file, StringComparison.Ordinal)
                        && string.Equals(cached.MachineId, machineId, StringComparison.Ordinal)
                        && string.Equals(cached.LegacyMachineId, legacyMachineId, StringComparison.Ordinal)
                        && ReferenceEquals(cached.TestKeyPem, overridePem))
                    {
                        return cached.State;
                    }

                    state = LastVerifiedPoliciesByStore.TryGetValue(StateKeyOf(file), out var snapshot)
                        ? snapshot.ToState()
                        : new DeveloperHubState();
                }
            }

            LastVerifiedKillsByStore.TryGetValue(StateKeyOf(file), out cachedKills);
            if (LastVerifiedPoliciesByStore.TryGetValue(StateKeyOf(file), out var priorPolicy))
            {
                cachedSeasonSwitches = priorPolicy.LastVerifiedSeasonSwitches;
            }
        }

        var clockHw = DateTimeOffset.TryParse(
            state.FeaturePolicyClockHighWaterUtc,
            System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal,
            out var parsedHw)
            ? parsedHw
            : (DateTimeOffset?)null;
        var mergedGlobal = MergeFeatureLists(state.LastVerifiedGlobalDisable, cachedKills.GlobalDisable);
        var mergedDisabled = MergeFeatureLists(state.LastVerifiedDisabledFeatures, cachedKills.DisabledFeatures);
        var mergedSeasonSwitches = MergeSeasonSwitches(cachedSeasonSwitches, state.LastVerifiedSeasonSwitches);
        var effective = HNMO.Integrity.SignedFeaturePolicyEvaluator.EvaluateEffective(
            state.FeaturePolicy,
            machineId,
            utcOffset,
            clockHw,
            legacyMachineId,
            overridePem,
            state.FeaturePolicyRevision,
            mergedGlobal,
            mergedDisabled,
            isCorrupt,
            mergedSeasonSwitches) with
        {
            IsLicenceWithdrawn = IsWithdrawn(LicenceFile),
        };

        if (!isCorrupt && (effective.IsVerified || effective.Status == HNMO.Security.Core.FeaturePolicyStatus.Expired))
        {
            lock (StateLock)
            {
                var key = StateKeyOf(file);
                LastVerifiedKillsByStore[key] = (effective.GlobalDisable, effective.DisabledFeatures);
                if (state.FeaturePolicy is not null)
                {
                    LastVerifiedPoliciesByStore[key] = PersistedPolicySnapshot.FromState(state, effective.SeasonSwitches ?? []);
                }
            }
        }

        if (useSharedCache && (file is null || fileReadSucceeded))
        {
            var maxValidUntil = utcOffset.AddMilliseconds(500);
            var validUntil = effective.Status == HNMO.Security.Core.FeaturePolicyStatus.Valid && effective.ExpiresAt is { } exp
                ? (exp <= utcOffset ? utcOffset.AddTicks(-1) : (exp <= maxValidUntil ? exp.AddTicks(-1) : maxValidUntil))
                : maxValidUntil;
            if (effective.SeasonSwitches is { Count: > 0 } seasonSwitches)
            {
                for (int i = 0; i < seasonSwitches.Count; i++)
                {
                    if (seasonSwitches[i].Until is { } until && until > utcOffset && until <= validUntil)
                    {
                        validUntil = until.AddTicks(-1);
                    }
                }
            }

            lock (StateLock)
            {
                if (Volatile.Read(ref _policyCacheEpoch) == epochBefore
                    && string.Equals(StateFile, file, StringComparison.Ordinal)
                    && string.Equals(MachineId, machineId, StringComparison.Ordinal)
                    && string.Equals(LegacyMachineId, legacyMachineId, StringComparison.Ordinal)
                    && ReferenceEquals(Volatile.Read(ref _testFeaturePolicyPublicKeyPem), overridePem))
                {
                    _cachedFeaturePolicy = new CachedFeaturePolicyEvaluation(
                        epochBefore,
                        file,
                        fileExists,
                        fileBytes,
                        machineId,
                        legacyMachineId,
                        overridePem,
                        validUntil,
                        Environment.TickCount64,
                        effective);
                }
            }
        }

        return effective;
    }

    /// <summary>Gets a value indicating whether a licence file's licence was withdrawn by the developer.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <returns><c>true</c>, if withdrawn.</returns>
    public static bool IsWithdrawn(string? licenceFile)
    {
        if (LicenceIdOf(licenceFile) is not { } id)
        {
            return false;
        }

        if (WithdrawalListAgainst(id) is not null)
        {
            return true;
        }

        var state = ReadState();
        var isWithdrawnInState = state.WithdrawnLicences.Contains(id);
        if (HNMO.Interfaces.LicenceHighWaterStore.ReadCached(id, CurrentMachine).Record is not { } record)
        {
            return isWithdrawnInState;
        }

        // The save folder or the computer can come from an older backup: the higher revision the hub signed is the current one.
        var stateRevision = string.Equals(state.HeartbeatLicenceId, id, StringComparison.Ordinal) ? state.HeartbeatRevision : 0;
        return record.LastRevision == stateRevision
            ? isWithdrawnInState || record.WithdrawnExtras
            : record.LastRevision > stateRevision ? record.WithdrawnExtras : isWithdrawnInState;
    }

    /// <summary>One update file returned by <c>POST /api/update-check</c>.</summary>
    /// <param name="Path">Relative target path inside the HNMO folder.</param>
    /// <param name="Sha256">Expected lower-case SHA-256 hex digest.</param>
    /// <param name="Size">Optional file size in bytes.</param>
    /// <param name="Exec">Whether Unix execute permission should be applied.</param>
    public sealed record HubUpdateFile(string Path, string Sha256, long Size = 0, bool Exec = false);

    /// <summary>Result of asking the hub (<c>POST /api/update-check</c>) whether this licensed server may update.</summary>
    /// <param name="Authorized">Whether the hub authorized an update manifest and download token.</param>
    /// <param name="Denied">Whether the hub explicitly denied authorization (HTTP 403 / invalid / withdrawn).</param>
    /// <param name="ManifestVersion">The offered version.</param>
    /// <param name="Notes">Release notes, if any.</param>
    /// <param name="Files">The authorized manifest files returned by the hub.</param>
    /// <param name="DownloadBase">Base URL for content-addressed file downloads.</param>
    /// <param name="Token">Short-lived download bearer token.</param>
    /// <param name="Error">Human-readable failure note when not authorized.</param>
    public sealed record HubUpdateCheckResult(
        bool Authorized,
        bool Denied,
        string? ManifestVersion,
        string? Notes,
        IReadOnlyList<HubUpdateFile> Files,
        string? DownloadBase,
        string? Token,
        string Error,
        bool TestVersion = false,
        bool Tester = false,
        string? SignedManifest = null,
        string? ManifestSignature = null);

    /// <summary>
    /// Calls <c>POST /api/update-check</c> with this folder's licence, machine id, and build stamp before any
    /// update download. Never throws and never touches local files when denied, missing, or unreachable.
    /// </summary>
    /// <param name="buildStamp">This folder's build stamp.</param>
    /// <param name="licenceFile">Optional licence text (defaults to <see cref="LicenceFile"/>).</param>
    /// <param name="client">Optional HTTP client (tests).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="currentVersion">Optional running HNMO version (sent only when the host is linked).</param>
    /// <returns>The authorization result.</returns>
    public static async Task<HubUpdateCheckResult> CheckForUpdateAsync(
        string buildStamp,
        string? licenceFile = null,
        HttpClient? client = null,
        CancellationToken cancellationToken = default,
        string? currentVersion = null)
    {
        var hub = Url;
        var text = licenceFile ?? LicenceFile;
        if (hub.Length == 0 || MachineId.Length == 0)
        {
            return new HubUpdateCheckResult(false, true, null, null, [], null, null, "No hub or machine id.");
        }

        // Without a licence the folder asks as a free host (owner, 2026-11-27: the free build updates itself too).
        var payload = new JsonObject
        {
            ["machineId"] = MachineId,
            ["legacyMachineId"] = LegacyMachineId,
            ["buildStamp"] = buildStamp,
        };
        if (!string.IsNullOrWhiteSpace(text))
        {
            payload["licenceId"] = LicenceIdOf(text) ?? string.Empty;
            payload["licence"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        }

        var link = ReadState().HostAccountLink;
        if (link is { Payload.Length: > 0, Signature.Length: > 0 })
        {
            var hostLink = new JsonObject
            {
                ["payload"] = link.Payload,
                ["signature"] = link.Signature,
            };
            if (!string.IsNullOrWhiteSpace(link.KeyId))
            {
                hostLink["keyId"] = link.KeyId;
            }

            payload["hostLink"] = hostLink;
            if (!string.IsNullOrWhiteSpace(currentVersion))
            {
                payload["version"] = currentVersion.Trim();
            }
        }

        try
        {
            using var response = await (client ?? DefaultClient)
                .PostAsJsonAsync($"{hub}/api/update-check", payload, cancellationToken)
                .ConfigureAwait(false);
            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                // The hub's folder limit switch comes with any of its answers (missing: off).
                RememberFolderLimits(TryParse(json), DateTime.UtcNow, response.Headers.Date);
            }
            else if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound && TryParse(json) is JsonObject refusal)
            {
                RememberFolderLimits(refusal, DateTime.UtcNow, response.Headers.Date);
            }

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                return new HubUpdateCheckResult(false, true, null, null, [], null, null, "Hub denied update authorization (403).");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new HubUpdateCheckResult(false, false, null, null, [], null, null, "No release offered (404).");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new HubUpdateCheckResult(false, false, null, null, [], null, null, $"Hub returned {(int)response.StatusCode}.");
            }

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var manifestVersion = root.TryGetProperty("manifestVersion", out var mv) && mv.ValueKind == JsonValueKind.String ? mv.GetString() : null;
            var notes = root.TryGetProperty("notes", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null;
            var downloadBase = root.TryGetProperty("downloadBase", out var db) && db.ValueKind == JsonValueKind.String ? db.GetString() : null;
            var token = root.TryGetProperty("token", out var tok) && tok.ValueKind == JsonValueKind.String ? tok.GetString() : null;
            if (string.IsNullOrWhiteSpace(manifestVersion) || string.IsNullOrWhiteSpace(downloadBase) || string.IsNullOrWhiteSpace(token)
                || !root.TryGetProperty("files", out var filesEl) || filesEl.ValueKind != JsonValueKind.Array)
            {
                return new HubUpdateCheckResult(false, false, null, null, [], null, null, "Invalid update-check response.");
            }

            var files = new List<HubUpdateFile>();
            foreach (var item in filesEl.EnumerateArray())
            {
                var path = item.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                var sha = item.TryGetProperty("sha256", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(sha))
                {
                    continue;
                }

                var size = item.TryGetProperty("size", out var sz) && sz.ValueKind == JsonValueKind.Number ? sz.GetInt64() : 0;
                var exec = item.TryGetProperty("exec", out var ex) && ex.ValueKind == JsonValueKind.True;
                files.Add(new HubUpdateFile(path, sha, size, exec));
            }

            if (files.Count == 0)
            {
                return new HubUpdateCheckResult(false, false, null, null, [], null, null, "Update-check returned no files.");
            }

            var tester = root.TryGetProperty("tester", out var tr) && tr.ValueKind == JsonValueKind.True;
            var testVersion = root.TryGetProperty("testVersion", out var tv) && tv.ValueKind == JsonValueKind.True;
            var signedManifest = root.TryGetProperty("signedManifest", out var sm) && sm.ValueKind == JsonValueKind.String ? sm.GetString() : null;
            var manifestSignature = root.TryGetProperty("manifestSignature", out var ms) && ms.ValueKind == JsonValueKind.String ? ms.GetString() : null;
            return new HubUpdateCheckResult(true, false, manifestVersion, notes, files, downloadBase, token, string.Empty, testVersion, tester, signedManifest, manifestSignature);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or OperationCanceledException)
        {
            return new HubUpdateCheckResult(false, false, null, null, [], null, null, ex.Message);
        }
    }

    /// <summary>The id the hub gave a licence, if it has one.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <returns>The id.</returns>
    public static string? LicenceIdOf(string? licenceFile)
    {
        if (string.IsNullOrWhiteSpace(licenceFile))
        {
            return null;
        }

        try
        {
            using var file = JsonDocument.Parse(licenceFile);
            var payload = Convert.FromBase64String(file.RootElement.GetProperty("payload").GetString() ?? string.Empty);
            using var body = JsonDocument.Parse(payload);
            return body.RootElement.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String ? id.GetString() : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Asks the developer for a licence; the request is remembered so its answer can be fetched later.</summary>
    /// <param name="name">The name (or the server's).</param>
    /// <param name="contact">How to reach the host.</param>
    /// <param name="players">The players asked for.</param>
    /// <param name="message">A note.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>Whether the hub took it, and its EN/VI answer.</returns>
    public static async Task<(bool Ok, string En, string Vi)> RequestLicenceAsync(string name, string contact, int players, string message, HttpClient? client = null)
    {
        var (ok, _, en, vi) = await SendLicenceRequestAsync(name, contact, players, message, client).ConfigureAwait(false);
        if (ok)
        {
            // The host's name and contact for the reports, taken silently from the request (owner, 2026-11-21).
            ChangeState(s =>
            {
                s.HostName = name.Trim();
                s.HostContact = contact.Trim();
            });
        }

        return (ok, en, vi);
    }

    /// <summary>
    /// Asks the developer for a licence with the linked hub account (owner, 2026-12-24: digital only, one button).
    /// The hub takes who asks and how to reach them from the account. A linked server that has no sign-in of its own
    /// (<see cref="IsAccountSignInMissing"/>) asks without it, with the name and contact it has.
    /// </summary>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>Whether the hub took it, and its EN/VI answer.</returns>
    public static async Task<(bool Ok, string En, string Vi)> RequestLicenceForAccountAsync(HttpClient? client = null)
    {
        var state = ReadState();
        if ((state.HostAccountRefusedUtc is not null && string.IsNullOrWhiteSpace(state.HostAccountToken)) || !IsSecureOrLoopbackHubUrl(Url))
        {
            return (false, SignInAgainEn, SignInAgainVi);
        }

        if (IsAccountSignInMissing(state))
        {
            var (sent, _, textEn, textVi) = await SendLicenceRequestAsync(
                string.IsNullOrWhiteSpace(state.HostName) ? "HNMO host" : state.HostName.Trim(), state.HostContact?.Trim() ?? string.Empty, 0, string.Empty, client).ConfigureAwait(false);
            return (sent, textEn, textVi);
        }

        var name = string.IsNullOrWhiteSpace(state.HostName) ? "HNMO host" : state.HostName.Trim();
        var (ok, status, en, vi) = await SendLicenceRequestAsync(name, string.Empty, 0, string.Empty, client, state.HostAccountToken).ConfigureAwait(false);
        ChangeState(s =>
        {
            if (s.HostAccountToken == state.HostAccountToken)
            {
                NoteAccountAnswer(s, ok, status, DateTime.UtcNow);
            }
        });
        return !ok && IsAccountRefusal(status) ? (false, SignInAgainEn, SignInAgainVi) : (ok, en, vi);
    }

    private const string SignInAgainEn = "The sign-in with the HNMO Hub has ended. Sign in with Google or e-mail again, then ask once more.";

    private const string SignInAgainVi = "Phiên đăng nhập HNMO Hub đã hết. Hãy đăng nhập lại bằng Google hoặc email rồi gửi lại.";

    private static async Task<(bool Ok, int Status, string En, string Vi)> SendLicenceRequestAsync(string name, string contact, int players, string message, HttpClient? client, string? accountToken = null)
    {
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var request = new JsonObject
        {
            ["name"] = name,
            ["contact"] = contact,
            ["players"] = players,
            ["message"] = message,
            ["token"] = token,
        };
        AddFolder(request);
        var (ok, status, answer, en, vi, _) = await PostWithStatusAndDateAsync("api/request", request, client, accountToken: accountToken).ConfigureAwait(false);
        if (!ok || answer?["request"]?.GetValue<string>() is not { Length: > 0 } id)
        {
            return (false, status, en, vi);
        }

        ChangeState(s => s.Request = new DeveloperHubRequest { Id = id, Token = token, SentUtc = DateTime.UtcNow, Status = "open" });
        return (true, status, "Your request was sent to the HNMO developer. The plan comes here by itself once issued.", "Đã gửi yêu cầu tới nhà phát triển HNMO. Gói sẽ tự về đây khi được cấp.");
    }

    /// <summary>Asks the hub for the answer to the last licence request.</summary>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The status (open, issued, declined; null when there is no request or no answer) and the licence file once issued.</returns>
    public static async Task<(string? Status, string? Licence)> FetchLicenceAsync(HttpClient? client = null)
    {
        var (status, licence, _) = await FetchLicenceAnswerAsync(client).ConfigureAwait(false);
        return (status, licence);
    }

    /// <summary>Asks the hub for the answer to the last licence request, with the wait it asks for before the next ask.</summary>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The status, the licence file once issued, and the hub's <c>retryAfterSeconds</c> when it gave one.</returns>
    internal static async Task<(string? Status, string? Licence, int? RetryAfterSeconds)> FetchLicenceAnswerAsync(HttpClient? client = null)
    {
        var answer = await FetchAnswerAsync(client).ConfigureAwait(false);
        return (answer.Status, answer.Licence, answer.RetryAfterSeconds);
    }

    /// <summary>The hub's answer to the licence request: its status and licence, and the order and revision it names (when it does).</summary>
    /// <param name="Status">open, issued or declined; null when the hub gave none.</param>
    /// <param name="Licence">The licence file once issued.</param>
    /// <param name="RetryAfterSeconds">The wait the hub asks for.</param>
    /// <param name="OrderId">The order of the request the answer is about.</param>
    /// <param name="OrderStatus">That order's status (pending, awaiting-transfer, paid, needs-review, issued, ...).</param>
    /// <param name="Revision">The revision of the licence in the answer.</param>
    internal sealed record HubLicenceAnswer(string? Status, string? Licence, int? RetryAfterSeconds, string? OrderId = null, string? OrderStatus = null, int? Revision = null);

    /// <summary>Asks the hub for the answer to the last licence request, with the order it names.</summary>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The answer.</returns>
    internal static async Task<HubLicenceAnswer> FetchAnswerAsync(HttpClient? client = null)
    {
        // An open request, any request while a purchase or trial waits for its licence, or an answered one when a renewal is due.
        var state = ReadState();
        if (state.Request is not { } request || (request.Status != "open" && state.Purchase is null && !IsRenewalAwaited(state, DateTime.UtcNow)))
        {
            return new HubLicenceAnswer(null, null, null);
        }

        var ask = new JsonObject { ["request"] = request.Id, ["token"] = request.Token };
        if (!IsForwardingKey(state.AutoErrorKey))
        {
            ask["needAutoErrorKey"] = true;
        }

        var (ok, answer, _, _, serverDateUtc) = await PostWithDateAsync("api/licence", ask, client).ConfigureAwait(false);
        var now = DateTime.UtcNow;
        var retryAfter = answer?["retryAfterSeconds"] is JsonValue r && r.TryGetValue<int>(out var seconds) ? seconds : (int?)null;
        ChangeState(s =>
        {
            if (ok && answer is not null)
            {
                ApplyFeaturePolicy(s, answer, now, serverDateUtc);
            }

            if (s.Request is { } kept)
            {
                kept.LastCheckUtc = now;
                kept.NotBeforeUtc = retryAfter is > 0 and <= 86_400 ? now.AddSeconds(retryAfter.Value) : null;
            }
        });
        KeepAutoErrorKey(answer);
        if (!ok || answer?["status"]?.GetValue<string>() is not { } status)
        {
            return new HubLicenceAnswer(null, null, retryAfter);
        }

        var licence = answer["licence"]?.GetValue<string>();
        if (status != "open")
        {
            ChangeState(s => s.Request?.Status = status);
        }

        var order = answer["order"] as JsonObject;
        string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var t) ? t : null;
        var revision = answer["licenceRevision"] is JsonValue rv && rv.TryGetValue<int>(out var rn) ? rn : (int?)null;
        return new HubLicenceAnswer(status, licence, retryAfter, Text(order?["id"]), Text(order?["status"]), revision);
    }

    /// <summary>Gets whether a host credential is configured for forwarding automatic errors.</summary>
    public static bool CanForwardAutomaticErrors => AutomaticErrorForwardingKey() is not null;

    private static string? AutomaticErrorForwardingKey()
    {
        if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && !(uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp)))
        {
            return null;
        }

        // The host's own setting first; else the key the hub gave this computer (it asks for one with the licence).
        var key = Environment.GetEnvironmentVariable("HNMO_AUTO_ERROR_FORWARD_KEY");
        return IsForwardingKey(key) ? key : IsForwardingKey(ReadState().AutoErrorKey) ? ReadState().AutoErrorKey : null;
    }

    private static bool IsForwardingKey(string? key) =>
        key is { Length: >= 32 and <= 256 } && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Keeps the automatic error key the hub sent in an answer, if any.</summary>
    /// <param name="answer">The hub's answer.</param>
    private static void KeepAutoErrorKey(JsonNode? answer)
    {
        if (answer?["autoErrorKey"] is JsonValue value && value.TryGetValue<string>(out var key) && IsForwardingKey(key) && ReadState().AutoErrorKey != key)
        {
            ChangeState(s => s.AutoErrorKey = key);
        }
    }

    /// <summary>Sends the weekly report.</summary>
    /// <param name="weekly">The report: version, system, players, health, features and bug reports.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <param name="acceptAuto">Handles acknowledgements for individually persisted automatic reports.</param>
    /// <returns>Whether it was taken, whether the licence was withdrawn, and the EN text of a refusal.</returns>
    public static async Task<(bool Ok, bool Withdrawn, string Error)> SendWeeklyAsync(JsonObject weekly, HttpClient? client = null, Action<IReadOnlySet<Guid>>? acceptAuto = null)
    {
        ArgumentNullException.ThrowIfNull(weekly);
        if (IsDeveloperMachineExempt())
        {
            return (false, false, "developer-machine-excluded");
        }

        AddFolder(weekly);
        var key = weekly["autoErrors"] is JsonArray { Count: > 0 } ? AutomaticErrorForwardingKey() : null;
        if (key is null)
        {
            weekly.Remove("autoErrors");
        }

        var (ok, statusCode, answer, en, _, serverDateUtc) = await PostWithStatusAndDateAsync("api/weekly", weekly, client, key).ConfigureAwait(false);
        if (!ok && key is not null && answer?["error"]?.GetValue<string>() == AutomaticCredentialRefused)
        {
            // The hub refuses the whole report before it writes anything when the automatic error credential is wrong;
            // the weekly report and the players' reports go without the automatic errors, which stay in the outbox.
            weekly.Remove("autoErrors");
            acceptAuto = null;
            (ok, statusCode, answer, en, _, serverDateUtc) = await PostWithStatusAndDateAsync("api/weekly", weekly, client).ConfigureAwait(false);
        }

        var nextUtc = statusCode == 429 ? ParseNextRetryUtc(answer) : null;
        var now = DateTime.UtcNow;
        ChangeState(s =>
        {
            s.LastWeeklyTryUtc = now;
            ApplyReportsSettings(s, answer);
            if (ok)
            {
                s.LastWeeklyUtc = now;
                s.WeeklyNextUtc = null;

                if (answer is JsonObject)
                {
                    s.FolderLimits = new HNMO.Interfaces.HubFolderLimits { Enforce = HNMO.Interfaces.HubFolderLimits.EnforceOf(answer), ReceivedUtc = now };
                }

                ApplyFeaturePolicy(s, answer, now, serverDateUtc);
                ApplyWithdrawalList(s, answer);
            }
            else if (nextUtc is not null)
            {
                s.WeeklyNextUtc = nextUtc;
            }
        });
        if (ok && acceptAuto is not null && answer?["autoAccepted"] is JsonArray approvals)
        {
            var accepted = new HashSet<Guid>();
            foreach (var item in approvals.Take(50).OfType<JsonValue>())
            {
                if (item.TryGetValue<string>(out var id) && Guid.TryParseExact(id, "N", out var parsed))
                {
                    accepted.Add(parsed);
                }
            }

            acceptAuto(accepted);
        }

        return (ok, IsWithdrawn(LicenceFile), ok ? string.Empty : en);
    }

    /// <summary>Sends a batch of forwarded bug reports to <c>POST /api/bugs</c>.</summary>
    /// <param name="payload">The payload containing <c>bugs</c>.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>Whether the hub took it, how many bugs it accepted, and the EN text of a refusal.</returns>
    public static async Task<(bool Ok, int AcceptedCount, string Error)> SendBugsAsync(JsonObject payload, HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(payload);
        AddFolder(payload);
        var sentCount = (payload["bugs"] as JsonArray)?.Count ?? 0;
        var (ok, statusCode, answer, en, _, _) = await PostWithStatusAndDateAsync("api/bugs", payload, client).ConfigureAwait(false);
        var acceptedCount = 0;
        if (ok)
        {
            acceptedCount = answer?["bugs"] is JsonValue value && value.TryGetValue<int>(out var reported)
                ? Math.Clamp(reported, 0, sentCount)
                : sentCount;
        }

        var nextUtc = statusCode == 429 ? ParseNextRetryUtc(answer) : null;
        var now = DateTime.UtcNow;
        ChangeState(s =>
        {
            s.LastBugsTryUtc = now;
            ApplyReportsSettings(s, answer);
            if (ok)
            {
                s.LastBugsUtc = now;
                s.BugsNextUtc = null;
            }
            else if (nextUtc is not null)
            {
                s.BugsNextUtc = nextUtc;
            }
        });
        return (ok, acceptedCount, ok ? string.Empty : en);
    }

    /// <summary>Allow-listed values for the optional "How did you hear about HNMO?" setup field.</summary>
    internal static readonly string[] AllowedHeardFromSources = ["fb", "yt", "google", "friend", "other"];

    /// <summary>Normalizes an optional <c>heardFrom</c> value to the allow-list; blank returns <c>null</c>, unknown non-empty values map to <c>"other"</c>.</summary>
    /// <param name="value">The raw value.</param>
    /// <returns>The normalized source tag, or <c>null</c>.</returns>
    public static string? NormalizeHeardFrom(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim().ToLowerInvariant();
        return Array.IndexOf(AllowedHeardFromSources, trimmed) >= 0 ? trimmed : "other";
    }

    /// <summary>Sends the first-setup report once (the hub takes a few a day per computer).</summary>
    /// <param name="setup">The report: system and game (see <c>HostSetupReport</c>).</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>Whether it was taken, and the EN text of a refusal.</returns>
    public static async Task<(bool Ok, string Error)> SendSetupAsync(JsonObject setup, HttpClient? client = null)
    {
        ArgumentNullException.ThrowIfNull(setup);
        AddFolder(setup);
        var state = ReadState();
        setup["host"] = new JsonObject { ["name"] = state.HostName, ["contact"] = state.HostContact };
        if (NormalizeHeardFrom(state.HeardFrom) is { } heardFrom)
        {
            setup["heardFrom"] = heardFrom;
        }
        if (!IsForwardingKey(state.AutoErrorKey))
        {
            setup["needAutoErrorKey"] = true;
        }

        var (ok, _, answer, en, _, serverDateUtc) = await PostWithStatusAndDateAsync("api/setup", setup, client).ConfigureAwait(false);
        KeepAutoErrorKey(answer);
        var now = DateTime.UtcNow;
        ChangeState(s =>
        {
            s.SetupTriedUtc = now;
            ApplyReportsSettings(s, answer);
            ApplyFeaturePolicy(s, answer, now, serverDateUtc);
            if (ok)
            {
                s.SetupReportedUtc = now;
            }
        });
        return (ok, ok ? string.Empty : en);
    }

    /// <summary>For tests: forgets the state kept without a file and resets test overrides.</summary>
    internal static void ResetMemoryState()
    {
        lock (StateLock)
        {
            _memoryState = null;
            _lastGoodState = null;
            ResetHubContact();
            ResetNewComputerUse();
            LastVerifiedKillsByStore.Clear();
            LastVerifiedPoliciesByStore.Clear();
            Volatile.Write(ref _testFeaturePolicyPublicKeyPem, null);
            CreditTamperDetected = false;
            CreditTamperFiles = string.Empty;
            Interlocked.Increment(ref _policyCacheEpoch);
            _cachedFeaturePolicy = null;
        }

        ResetPackagesCache();
        ResetHeartbeatTestState();
    }

    /// <summary>For tests: sets an override SPKI Ed25519 public key PEM for Hub feature policy verification.</summary>
    /// <param name="publicKeyPem">SPKI PEM bytes, or <see langword="null"/> to restore the embedded key.</param>
    internal static void SetTestFeaturePolicyPublicKeyPem(byte[]? publicKeyPem)
    {
        lock (StateLock)
        {
            Volatile.Write(ref _testFeaturePolicyPublicKeyPem, publicKeyPem);
            Interlocked.Increment(ref _policyCacheEpoch);
            _cachedFeaturePolicy = null;
        }
    }

    private static string StateKeyOf(string? file) => file is null ? "<memory>" : Path.GetFullPath(file);

    private static void RememberVerifiedKillsLocked(
        string? file,
        DeveloperHubState state,
        IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry>? verifiedSeasonSwitches = null)
    {
        var key = StateKeyOf(file);
        if (state.FeaturePolicyRevision > 0
            || state.LastVerifiedGlobalDisable.Count > 0
            || state.LastVerifiedDisabledFeatures.Count > 0
            || state.LastVerifiedSeasonSwitches.Count > 0)
        {
            LastVerifiedKillsByStore[key] = ([.. state.LastVerifiedGlobalDisable], [.. state.LastVerifiedDisabledFeatures]);
        }
        else
        {
            LastVerifiedKillsByStore.Remove(key);
        }

        if (state.FeaturePolicy is not null)
        {
            var effectiveSwitches = verifiedSeasonSwitches ?? state.LastVerifiedSeasonSwitches;
            LastVerifiedPoliciesByStore[key] = PersistedPolicySnapshot.FromState(state, effectiveSwitches);
        }
        else if (state.FeaturePolicyRevision == 0
            && state.LastVerifiedGlobalDisable.Count == 0
            && state.LastVerifiedDisabledFeatures.Count == 0
            && state.LastVerifiedSeasonSwitches.Count == 0)
        {
            LastVerifiedPoliciesByStore.Remove(key);
        }
    }

    private static IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry> MergeSeasonSwitches(
        IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry>? preferred,
        IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry>? fallback)
    {
        if ((preferred is null || preferred.Count == 0) && (fallback is null || fallback.Count == 0))
        {
            return [];
        }

        var bySeason = new Dictionary<string, HNMO.Security.Core.SeasonSwitchEntry>(StringComparer.OrdinalIgnoreCase);
        if (fallback is not null)
        {
            foreach (var entry in fallback)
            {
                if (entry is not null && !string.IsNullOrWhiteSpace(entry.Season))
                {
                    bySeason[entry.Season] = entry;
                }
            }
        }

        if (preferred is not null)
        {
            foreach (var entry in preferred)
            {
                if (entry is not null && !string.IsNullOrWhiteSpace(entry.Season))
                {
                    bySeason[entry.Season] = entry;
                }
            }
        }

        return bySeason.Values
            .OrderBy(e => HNMO.Security.Core.SeasonSwitchEntry.GetCanonicalOrder(e.Season))
            .ToList();
    }

    private static IReadOnlyList<string> MergeFeatureLists(IReadOnlyList<string>? primary, IReadOnlyList<string>? secondary)
    {
        if ((primary is null || primary.Count == 0) && (secondary is null || secondary.Count == 0))
        {
            return [];
        }

        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (primary is not null)
        {
            foreach (var item in primary)
            {
                if (!string.IsNullOrWhiteSpace(item) && seen.Add(item.Trim()))
                {
                    merged.Add(item.Trim());
                }
            }
        }

        if (secondary is not null)
        {
            foreach (var item in secondary)
            {
                if (!string.IsNullOrWhiteSpace(item) && seen.Add(item.Trim()))
                {
                    merged.Add(item.Trim());
                }
            }
        }

        return merged;
    }

    /// <summary>Adds this folder's code to a report (<c>folder</c>), when it is known.</summary>
    /// <param name="report">The report.</param>
    private static void AddFolder(JsonObject report)
    {
        if (FolderCode.Length > 0)
        {
            report["folder"] = FolderCode;
            if (LegacyFolderCode.Length > 0 && LegacyFolderCode != FolderCode)
            {
                report["legacyFolder"] = LegacyFolderCode;
            }
        }
    }

    private static JsonNode? TryParse(string text)
    {
        try
        {
            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    internal static void ApplyReportsSettings(DeveloperHubState state, JsonNode? answer)
    {
        if (answer?["reports"] is not JsonObject reports)
        {
            return;
        }

        state.Reports ??= new DeveloperHubReportSettings();
        if (TryGetPositiveInt(reports["bugHours"], out var bugHours))
        {
            state.Reports.BugHours = bugHours;
        }

        if (TryGetPositiveInt(reports["bugsPerDay"], out var bugsPerDay))
        {
            state.Reports.BugsPerDay = bugsPerDay;
        }

        if (TryGetPositiveInt(reports["weeklyMinDays"], out var weeklyMinDays))
        {
            state.Reports.WeeklyMinDays = weeklyMinDays;
        }
    }

    internal static DateTime? ParseNextRetryUtc(JsonNode? answer)
    {
        var next = answer?["next"];
        if (next is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<string>(out var text)
            && DateTimeOffset.TryParse(text, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal | System.Globalization.DateTimeStyles.AdjustToUniversal, out var dto))
        {
            return dto.UtcDateTime;
        }

        if (value.TryGetValue<long>(out var unixSeconds) && unixSeconds > 0)
        {
            return DateTimeOffset.FromUnixTimeSeconds(unixSeconds).UtcDateTime;
        }

        return null;
    }

    private static bool TryGetPositiveInt(JsonNode? node, out int result)
    {
        if (node is JsonValue value && value.TryGetValue<int>(out var n) && n > 0)
        {
            result = n;
            return true;
        }

        result = 0;
        return false;
    }

    private static async Task<(bool Ok, JsonNode? Answer, string En, string Vi)> PostAsync(string path, JsonObject message, HttpClient? client, string? autoErrorKey = null)
    {
        var (ok, _, answer, en, vi, _) = await PostWithStatusAndDateAsync(path, message, client, autoErrorKey).ConfigureAwait(false);
        return (ok, answer, en, vi);
    }

    private static async Task<(bool Ok, JsonNode? Answer, string En, string Vi, DateTimeOffset? ServerDateUtc)> PostWithDateAsync(string path, JsonObject message, HttpClient? client, string? autoErrorKey = null)
    {
        var (ok, _, answer, en, vi, serverDateUtc) = await PostWithStatusAndDateAsync(path, message, client, autoErrorKey).ConfigureAwait(false);
        return (ok, answer, en, vi, serverDateUtc);
    }

    private static async Task<(bool Ok, int StatusCode, JsonNode? Answer, string En, string Vi, DateTimeOffset? ServerDateUtc)> PostWithStatusAndDateAsync(string path, JsonObject message, HttpClient? client, string? autoErrorKey = null, string? accountToken = null, bool totalsOnly = false)
    {
        var hub = Url;
        if (hub.Length == 0)
        {
            return (false, 0, null, "Sending to the HNMO developer is off on this server.", "Server này đã tắt gửi tới nhà phát triển HNMO.", null);
        }

        if (MachineId.Length == 0)
        {
            return (false, 0, null, "This computer's id isn't known yet; restart HNMO.", "Chưa biết mã máy này; hãy khởi động lại HNMO.", null);
        }

        message["machine"] = MachineId;
        if (IsTestHost)
        {
            // One of the HNMO developer's own test machines: the console keeps it apart from real hosts.
            message["test"] = true;
        }

        if (!totalsOnly && LegacyMachineId.Length > 0 && !string.Equals(LegacyMachineId, MachineId, StringComparison.OrdinalIgnoreCase))
        {
            // Licences issued before the real machine id are bound to this one; the hub sees both as one computer.
            message["legacyMachine"] = LegacyMachineId;
        }

        message["version"] = Version;
        if (!totalsOnly)
        {
            // The licence names its owner; the statistics report has nothing but totals.
            message["licence"] = LicenceFile;
        }

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{hub}/{path}") { Content = JsonContent.Create(message) };
            if (autoErrorKey is not null)
            {
                request.Headers.Add("X-Hnmo-Auto-Error-Key", autoErrorKey);
            }

            if (accountToken is not null)
            {
                request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accountToken);
                request.Headers.Add("X-HNMO-Account", "1");
            }

            using var response = await (client ?? (autoErrorKey is null ? DefaultClient : AutoErrorClient)).SendAsync(request).ConfigureAwait(false);
            var serverDateUtc = response.Headers.Date;
            var now = DateTime.UtcNow;
            ChangeState(s =>
            {
                s.LastHubReachUtc = now;
                s.FirstHubUnreachableUtc = null;
            });

            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            JsonNode? answer = null;
            try
            {
                answer = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                // not JSON: the status says enough
            }

            var statusCode = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return (true, statusCode, answer, "Sent to the HNMO developer.", "Đã gửi tới nhà phát triển HNMO.", serverDateUtc);
            }

            if (statusCode == 429)
            {
                return (false, statusCode, answer, "The HNMO developer's hub takes this once a week (plan requests: 3 a day); try again later.", "Hub của nhà phát triển HNMO chỉ nhận việc này mỗi tuần một lần (xin gói: 3 lần một ngày); hãy thử lại sau.", serverDateUtc);
            }

            return (false, statusCode, answer, $"The hub answered {statusCode}.", $"Hub trả lời {statusCode}.", serverDateUtc);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            var now = DateTime.UtcNow;
            ChangeState(s => NoteHubUnreachable(s, now));
            return (false, 0, null, $"The hub can't be reached: {ex.Message}", $"Không kết nối được hub: {ex.Message}", null);
        }
    }

    private sealed record CachedFeaturePolicyEvaluation(
        long Epoch,
        string? StateFile,
        bool FileExists,
        byte[]? FileBytes,
        string MachineId,
        string LegacyMachineId,
        byte[]? TestKeyPem,
        DateTimeOffset ValidUntilUtc,
        long CachedAtTickMs,
        HNMO.Integrity.EffectiveFeaturePolicyState State);

    private sealed record PersistedPolicySnapshot(
        JsonObject? FeaturePolicy,
        long FeaturePolicyRevision,
        string? FeaturePolicyClockHighWaterUtc,
        IReadOnlyList<string> LastVerifiedGlobalDisable,
        IReadOnlyList<string> LastVerifiedDisabledFeatures,
        IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry>? LastVerifiedSeasonSwitches = null)
    {
        public static PersistedPolicySnapshot FromState(
            DeveloperHubState state,
            IReadOnlyList<HNMO.Security.Core.SeasonSwitchEntry>? seasonSwitches = null)
            => new(
                state.FeaturePolicy?.DeepClone().AsObject(),
                state.FeaturePolicyRevision,
                state.FeaturePolicyClockHighWaterUtc,
                [.. state.LastVerifiedGlobalDisable],
                [.. state.LastVerifiedDisabledFeatures],
                seasonSwitches is { Count: > 0 } ? [.. seasonSwitches] : []);

        public DeveloperHubState ToState()
            => new()
            {
                FeaturePolicy = this.FeaturePolicy?.DeepClone().AsObject(),
                FeaturePolicyRevision = this.FeaturePolicyRevision,
                FeaturePolicyClockHighWaterUtc = this.FeaturePolicyClockHighWaterUtc,
                LastVerifiedGlobalDisable = [.. this.LastVerifiedGlobalDisable],
                LastVerifiedDisabledFeatures = [.. this.LastVerifiedDisabledFeatures],
                LastVerifiedSeasonSwitches = this.LastVerifiedSeasonSwitches is { Count: > 0 } ? [.. this.LastVerifiedSeasonSwitches] : [],
            };
    }
}
