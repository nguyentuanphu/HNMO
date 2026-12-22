// <copyright file="DeveloperHub.Heartbeat.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;

/// <summary>
/// Paid-only hourly concurrency heartbeat client (<c>POST /api/licence-heartbeat</c>, 1.0.9 Task L1–L4).
/// Free hosts (no licence) send zero heartbeats, never touch <c>FirstHubUnreachableUtc</c>, and never touch
/// <see cref="LicenceHighWaterStore"/>.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>Random UUIDv4 generated once per process start (in-memory only, never persisted).</summary>
    public static string BootId { get; } = Guid.NewGuid().ToString("D").ToLowerInvariant();

    /// <summary>Minimum interval between scheduled hourly paid-licence heartbeats (with slight slack for hourly ticks).</summary>
    public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromMinutes(55);

    /// <summary>The status while the host has to confirm this computer on the hub (reinstalled system, new computer id or key).</summary>
    public const string ConfirmComputerStatus = "confirm-computer";

    /// <summary>The longest wait the hub can ask for (<c>retryAfterSeconds</c>).</summary>
    private static readonly TimeSpan MaximumRetryWait = TimeSpan.FromDays(1);

    /// <summary>How far this computer's clock may be from the hub's before a refused heartbeat is sent again with the hub's time.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(2);

    private static byte[]? _testHeartbeatPublicKeyPem;
    private static string? _bootIdOverrideForTests;

    /// <summary>Gets or sets a test override for <see cref="BootId"/>.</summary>
    internal static string? BootIdOverrideForTests
    {
        get => Volatile.Read(ref _bootIdOverrideForTests);
        set => Volatile.Write(ref _bootIdOverrideForTests, value);
    }

    private static string ActiveBootId => BootIdOverrideForTests ?? BootId;

    /// <summary>Outcome of a paid-licence concurrency heartbeat attempt.</summary>
    /// <param name="Sent">Whether a request was actually transmitted to the Hub.</param>
    /// <param name="Verified">Whether the Hub returned a cryptographically verified lease envelope.</param>
    /// <param name="Status">Verified lease status or <c>machine-mismatch</c> on HTTP 403 mismatch.</param>
    /// <param name="WithdrawnExtras">Whether paid extras were withdrawn (falls back to Free 10 + all features).</param>
    /// <param name="AllowedConcurrentBoots">Allowed concurrent boot count reported by the Hub.</param>
    /// <param name="ObservedConcurrentBoots">Observed concurrent boot count reported by the Hub.</param>
    /// <param name="ConcurrentFlag">Whether concurrency exceeded <paramref name="AllowedConcurrentBoots"/>.</param>
    /// <param name="LegacyMoved">Whether the Hub performed the one-time L4 legacy-to-real migration.</param>
    /// <param name="LegacyRetired">Whether the licence's legacy binding is permanently retired.</param>
    /// <param name="NoticeEn">Plain English notice from the Hub.</param>
    /// <param name="NoticeVi">Plain Vietnamese notice from the Hub.</param>
    /// <param name="MigratedLicence">Optional signed replacement licence inside the verified lease claims.</param>
    /// <param name="HubUtc">Authoritative Hub UTC timestamp from the verified lease.</param>
    /// <param name="Error">Diagnostic error string when not verified.</param>
    /// <param name="LicenceId">The licence the verified lease is for.</param>
    /// <param name="Revision">The verified lease's revision.</param>
    public sealed record LicenceHeartbeatResult(
        bool Sent,
        bool Verified,
        string? Status,
        bool WithdrawnExtras,
        int AllowedConcurrentBoots,
        int ObservedConcurrentBoots,
        bool ConcurrentFlag,
        bool LegacyMoved,
        bool LegacyRetired,
        string? NoticeEn,
        string? NoticeVi,
        string? MigratedLicence,
        DateTimeOffset? HubUtc,
        string Error,
        string? LicenceId = null,
        long Revision = 0);

    /// <summary>Overrides the Ed25519 public key PEM used to verify heartbeat leases in tests.</summary>
    /// <param name="publicKeyPem">SPKI PEM bytes, or <see langword="null"/> to restore embedded Hub key.</param>
    internal static void SetTestLicenceHeartbeatPublicKeyPem(byte[]? publicKeyPem)
        => Volatile.Write(ref _testHeartbeatPublicKeyPem, publicKeyPem);

    /// <summary>Gets whether the hourly heartbeat should fire now (paid licences only with Hub enabled).</summary>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> when due.</returns>
    public static bool IsHeartbeatDue(DateTime nowUtc)
    {
        if (Url.Length == 0 || string.IsNullOrWhiteSpace(LicenceFile) || LicenceIdOf(LicenceFile) is null)
        {
            return false;
        }

        var state = ReadState();
        if (state.HeartbeatNextUtc is { } next && nowUtc < next && next - nowUtc <= MaximumRetryWait)
        {
            return false;
        }

        // A last time in the future was written while this computer's clock was wrong: it must not hold the heartbeats back.
        return state.LastHeartbeatUtc is not { } last || nowUtc < last || nowUtc - last >= HeartbeatInterval;
    }

    /// <summary>Returns whether a licence's legacy computer-name binding has been permanently retired.</summary>
    /// <param name="licenceId">The licence identifier.</param>
    /// <returns><see langword="true"/> if retired in state or high-water store.</returns>
    public static bool IsLegacyRetired(string? licenceId)
    {
        if (string.IsNullOrWhiteSpace(licenceId))
        {
            return false;
        }

        var id = licenceId.Trim();
        var record = LicenceHighWaterStore.ReadCached(id, CurrentMachine).Record;
        if (record is { LegacyMovedHere: true })
        {
            // It moved to this very computer: the licence file from before (a restored backup) is still this computer's own.
            return false;
        }

        return record is { LegacyRetired: true } || ReadState().RetiredLegacyLicenceIds.Contains(id);
    }

    /// <summary>
    /// Retires a licence's legacy computer-name binding after its replacement (<see cref="LicenceHeartbeatResult.MigratedLicence"/>)
    /// was installed. Not before: until then the old licence is the one this server runs on.
    /// </summary>
    /// <param name="result">The verified heartbeat which brought the replacement.</param>
    public static void ConfirmLegacyMove(LicenceHeartbeatResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (!result.Verified || !result.LegacyRetired || result.HubUtc is not { } hubUtc || string.IsNullOrWhiteSpace(result.LicenceId) || MachineId.Length == 0)
        {
            return;
        }

        LicenceHighWaterStore.TryAdvance(result.LicenceId, MachineId, hubUtc, result.WithdrawnExtras, legacyRetired: true, result.Revision, DateTimeOffset.UtcNow, legacyMovedHere: result.LegacyMoved);
        ChangeState(s => RememberLegacyRetired(s, result.LicenceId));
    }

    /// <summary>
    /// Sends a single signed concurrency heartbeat (<c>POST /api/licence-heartbeat</c>) for a paid licence.
    /// Free hosts (empty licence) return immediately without making HTTP calls or touching state/high-water files.
    /// </summary>
    /// <param name="client">Optional HTTP client (tests).</param>
    /// <param name="hasRealMachineIdOverride">Optional override for <see cref="HostMachineIdentity.HasRealSystemId"/> (tests).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Structured heartbeat outcome.</returns>
    public static async Task<LicenceHeartbeatResult> SendLicenceHeartbeatAsync(
        HttpClient? client = null,
        bool? hasRealMachineIdOverride = null,
        CancellationToken cancellationToken = default)
    {
        var endpoint = DeveloperHubAddress.LicenceHeartbeat;
        var licenceText = LicenceFile;
        if (endpoint.Length == 0 || string.IsNullOrWhiteSpace(licenceText))
        {
            return Skipped("free-or-hub-off");
        }

        var licenceId = LicenceIdOf(licenceText)?.Trim();
        if (string.IsNullOrWhiteSpace(licenceId) || MachineId.Length == 0)
        {
            return Skipped("missing-licence-id-or-machine");
        }

        var machine = MachineId.Trim().ToLowerInvariant();
        var legacyMachine = LegacyMachineId.Length > 0 && !string.Equals(LegacyMachineId, machine, StringComparison.OrdinalIgnoreCase)
            ? LegacyMachineId.Trim().ToLowerInvariant()
            : null;
        var bootId = ActiveBootId;
        var hasRealMachineId = hasRealMachineIdOverride ?? HostMachineIdentity.HasRealSystemId;
        if (BuildHeartbeat(DateTimeOffset.UtcNow) is not { } heartbeat)
        {
            return Skipped("proof-key-unavailable");
        }

        try
        {
            var response = await PostAsync(heartbeat).ConfigureAwait(false);
            using var firstResponse = response;
            if (!response.IsSuccessStatusCode
                && response.Headers.Date is { } hubTime
                && (hubTime - DateTimeOffset.UtcNow).Duration() > ClockTolerance
                && BuildHeartbeat(hubTime.ToUniversalTime()) is { } corrected)
            {
                // This computer's clock is wrong: said again with the hub's time, so that alone never keeps a plan from being confirmed.
                response = await PostAsync(corrected).ConfigureAwait(false);
            }

            using var lastResponse = response;
            var now = DateTime.UtcNow;
            var rawJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var keys = ResolveHeartbeatKeys();
            var existingHw = LicenceHighWaterStore.Read(licenceId, machine);
            var persistedHubUtc = LatestKnownHubUtc(licenceId, existingHw);

            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                var signedRejection = LicenceHeartbeatVerifier.VerifyWithKeys(
                    Encoding.UTF8.GetBytes(rawJson),
                    keys,
                    licenceId,
                    machine,
                    bootId,
                    persistedHubUtc);
                if (signedRejection.IsValid && signedRejection.Claims is { } rejectedClaims)
                {
                    return ApplyVerifiedHeartbeatLease(existingHw, rejectedClaims, now);
                }

                var err = ExtractErrorString(rawJson);

                // Not signed, so it ends nothing by itself: the hub knows this licence on another computer id, or with another key.
                var status = err switch
                {
                    "proof-key-mismatch" => ConfirmComputerStatus,
                    // Refused although the licence is this computer's own: not signed, so not believed.
                    "machine-mismatch" when !LocalLicenceReportsMachineMismatch(licenceText, machine, legacyMachine, keys, now, licenceId) => null,
                    "machine-mismatch" when NewComputerSince(licenceText, now) is not null => ConfirmComputerStatus,
                    "machine-mismatch" => "machine-mismatch",
                    _ => null,
                };
                ChangeState(s =>
                {
                    NoteUnconfirmed(s);
                    if (status is not null)
                    {
                        BeginHeartbeatLicence(s, licenceId);
                        s.HeartbeatStatus = status;
                        s.HeartbeatNoticeEn = null;
                        s.HeartbeatNoticeVi = null;
                    }
                });
                return new LicenceHeartbeatResult(true, false, status, false, 1, 0, false, false, false, null, null, null, null, err ?? "forbidden");
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                var retryAfterSeconds = ExtractRetryAfterSeconds(rawJson, response);
                ChangeState(s =>
                {
                    NoteUnconfirmed(s);
                    if (retryAfterSeconds is { } secs)
                    {
                        s.HeartbeatNextUtc = now.AddSeconds(secs);
                    }
                });
                return new LicenceHeartbeatResult(true, false, null, false, 1, 0, false, false, false, null, null, null, null, $"http-{(int)response.StatusCode}");
            }

            if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed or HttpStatusCode.NotImplemented)
            {
                // The hub is there but doesn't have this endpoint (yet): nothing to do with this host's connection, so no grace starts.
                // Once it confirmed this licence the endpoint exists, and a missing one is a failed try like any other.
                if (existingHw.Record is { HasConfirmation: true })
                {
                    ChangeState(NoteUnconfirmed);
                }

                return new LicenceHeartbeatResult(true, false, null, false, 1, 0, false, false, false, null, null, null, null, "not-supported");
            }

            if (!response.IsSuccessStatusCode)
            {
                ChangeState(NoteUnconfirmed);
                return new LicenceHeartbeatResult(true, false, null, false, 1, 0, false, false, false, null, null, null, null, $"http-{(int)response.StatusCode}");
            }

            var validation = LicenceHeartbeatVerifier.VerifyWithKeys(
                Encoding.UTF8.GetBytes(rawJson),
                keys,
                licenceId,
                machine,
                bootId,
                persistedHubUtc);
            if (!validation.IsValid || validation.Claims is not { } claims)
            {
                // Unverified HTTP 200 (proxy/captive portal/tampered envelope) must never reset grace or advance last-reach.
                ChangeState(NoteUnconfirmed);
                return new LicenceHeartbeatResult(true, false, null, false, 1, 0, false, false, false, null, null, null, null, validation.Status.ToString());
            }

            return ApplyVerifiedHeartbeatLease(existingHw, claims, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            ChangeState(NoteUnconfirmed);
            return new LicenceHeartbeatResult(false, false, null, false, 1, 0, false, false, false, null, null, null, null, ex.Message);
        }

        Task<HttpResponseMessage> PostAsync(JsonObject body)
            => (client ?? DefaultClient).PostAsJsonAsync(endpoint, body, cancellationToken);

        void NoteUnconfirmed(DeveloperHubState state)
        {
            var now = DateTime.UtcNow;
            NoteHubUnreachable(state, now);
            LicenceHighWaterStore.MarkUnconfirmed(licenceId, machine, new DateTimeOffset(now));
        }

        JsonObject? BuildHeartbeat(DateTimeOffset sentAt)
        {
            var sentAtUtc = sentAt.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            var proofMessage = LicenceHeartbeatVerifier.BuildProofMessage(licenceId, machine, legacyMachine, bootId, sentAtUtc, hasRealMachineId);
            if (LicenceBeatKeyStore.SignProof(machine, proofMessage) is not { } proof)
            {
                return null;
            }

            var body = new JsonObject
            {
                ["licenceId"] = licenceId,
                ["licence"] = licenceText,
                ["machine"] = machine,
                ["bootId"] = bootId,
                ["sentAtUtc"] = sentAtUtc,
                ["hasRealMachineId"] = hasRealMachineId,
                ["proof"] = new JsonObject
                {
                    ["pubKeySpki"] = proof.PubKeySpkiBase64,
                    ["signature"] = proof.SignatureBase64,
                },
            };
            if (legacyMachine is not null)
            {
                body["legacyMachine"] = legacyMachine;
            }

            return body;
        }
    }

    /// <summary>The latest hub time verified for this licence: an answer older than it is refused, also when the stored record is lost.</summary>
    private static DateTimeOffset? LatestKnownHubUtc(string licenceId, LicenceHighWaterStore.LicenceHighWaterReadResult existingHw)
    {
        var stored = existingHw.IsValid ? existingHw.Record?.LastHubUtc : null;
        var state = ReadState();
        if (!string.Equals(state.HeartbeatLicenceId, licenceId, StringComparison.Ordinal) || state.LastHeartbeatHubUtc is not { } last)
        {
            return stored;
        }

        var remembered = new DateTimeOffset(DateTime.SpecifyKind(last, DateTimeKind.Utc));
        return stored > remembered ? stored : remembered;
    }

    /// <summary>Clears the heartbeat values of another licence, so a new one is never judged by the old one's revision or notice.</summary>
    private static void BeginHeartbeatLicence(DeveloperHubState state, string licenceId)
    {
        if (string.Equals(state.HeartbeatLicenceId, licenceId, StringComparison.Ordinal))
        {
            return;
        }

        state.HeartbeatLicenceId = licenceId;
        state.HeartbeatRevision = 0;
        state.HeartbeatStatus = null;
        state.HeartbeatWithdrawnExtras = false;
        state.HeartbeatConcurrentFlag = false;
        state.HeartbeatNoticeEn = null;
        state.HeartbeatNoticeVi = null;
        state.LastHeartbeatHubUtc = null;
        state.PlanConfirmedHubUtc = null;
        state.PlanConfirmedMachine = null;
    }

    private static void RememberLegacyRetired(DeveloperHubState state, string licenceId)
    {
        if (!state.RetiredLegacyLicenceIds.Contains(licenceId))
        {
            state.RetiredLegacyLicenceIds.Add(licenceId);
        }
    }

    private static LicenceHeartbeatResult ApplyVerifiedHeartbeatLease(
        LicenceHighWaterStore.LicenceHighWaterReadResult existingHw,
        LicenceHeartbeatClaims claims,
        DateTime now)
    {
        var retireLegacy = claims.LegacyRetired || string.Equals(claims.Status, "legacy-rejected", StringComparison.Ordinal);

        // With a replacement licence in the answer, the old binding is retired once the replacement is installed (ConfirmLegacyMove).
        var retireNow = retireLegacy && string.IsNullOrWhiteSpace(claims.MigratedLicence);
        var isConfirmation = !claims.WithdrawnExtras && claims.Status is "active" or "concurrent-flagged";
        var claimsHubUtc = claims.HubUtc.ToUniversalTime();
        var stored = existingHw.Record;
        var before = ReadState();
        var isWithdrawnInState = before.WithdrawnLicences.Contains(claims.LicenceId)
            || (before.HeartbeatWithdrawnExtras && string.Equals(before.HeartbeatLicenceId, claims.LicenceId, StringComparison.Ordinal));
        var stateRevision = string.Equals(before.HeartbeatLicenceId, claims.LicenceId, StringComparison.Ordinal) ? before.HeartbeatRevision : 0;

        // A withdrawal ends with a higher revision than its own: this answer's, or one the other place already holds (either can come
        // from an older backup).
        var givenBackSinceStored = !isWithdrawnInState && stateRevision > stored?.LastRevision;
        var givenBackSinceState = stored is { WithdrawnExtras: false } && stored.LastRevision > stateRevision;
        var hwAdvanced = LicenceHighWaterStore.TryAdvance(
            claims.LicenceId,
            claims.Machine,
            claims.HubUtc,
            claims.WithdrawnExtras,
            retireNow,
            claims.Revision,
            new DateTimeOffset(DateTime.SpecifyKind(now, DateTimeKind.Utc)),
            replacesWithdrawal: givenBackSinceStored,
            confirmsPlan: isConfirmation);
        var storedAllowsClear = stored is not { WithdrawnExtras: true }
            || (hwAdvanced && (givenBackSinceStored || (claims.Revision > stored.LastRevision && claimsHubUtc >= stored.LastHubUtc.ToUniversalTime())));
        var isLaterThanState = before.LastHeartbeatHubUtc is not { } lastHubUtc || claimsHubUtc.UtcDateTime >= lastHubUtc;
        var stateAllowsClear = !isWithdrawnInState || givenBackSinceState || (claims.Revision > stateRevision && isLaterThanState);
        var canClearWithdrawn = !claims.WithdrawnExtras && storedAllowsClear && stateAllowsClear;
        var effectiveWithdrawn = claims.WithdrawnExtras;
        var effectiveStatus = claims.Status;

        ChangeState(s =>
        {
            BeginHeartbeatLicence(s, claims.LicenceId);
            var prevHubUtc = s.LastHeartbeatHubUtc is { } lastHub
                ? new DateTimeOffset(DateTime.SpecifyKind(lastHub, DateTimeKind.Utc), TimeSpan.Zero)
                : (DateTimeOffset?)null;
            var wasWithdrawn = s.WithdrawnLicences.Contains(claims.LicenceId)
                || s.HeartbeatWithdrawnExtras
                || stored is { WithdrawnExtras: true };
            var stillLatched = !claims.WithdrawnExtras && wasWithdrawn && !canClearWithdrawn;

            s.LastHubReachUtc = now;
            s.FirstHubUnreachableUtc = null;
            s.HeartbeatNextUtc = null;
            s.LastHeartbeatUtc = now;
            if (prevHubUtc is null || claimsHubUtc > prevHubUtc.Value)
            {
                s.LastHeartbeatHubUtc = claims.HubUtc.UtcDateTime;
            }

            s.HeartbeatAllowedConcurrentBoots = claims.AllowedConcurrentBoots;
            s.HeartbeatObservedConcurrentBoots = claims.ObservedConcurrentBoots;
            s.HeartbeatConcurrentFlag = claims.ConcurrentFlag;
            s.HeartbeatRevision = Math.Max(s.HeartbeatRevision, claims.Revision);
            s.HeartbeatGraceExpiresUtc = claims.GraceExpiresUtc.ToString("O", CultureInfo.InvariantCulture);

            if (claims.WithdrawnExtras)
            {
                s.HeartbeatStatus = claims.Status;
                s.HeartbeatWithdrawnExtras = true;
                s.HeartbeatNoticeEn = claims.NoticeEn;
                s.HeartbeatNoticeVi = claims.NoticeVi;
                if (!s.WithdrawnLicences.Contains(claims.LicenceId))
                {
                    s.WithdrawnLicences.Add(claims.LicenceId);
                }
            }
            else if (stillLatched)
            {
                s.HeartbeatWithdrawnExtras = true;
                s.HeartbeatStatus = "withdrawn-extras";
                effectiveWithdrawn = true;
                effectiveStatus = "withdrawn-extras";
            }
            else
            {
                s.HeartbeatStatus = claims.Status;
                s.HeartbeatWithdrawnExtras = false;
                s.HeartbeatNoticeEn = claims.NoticeEn;
                s.HeartbeatNoticeVi = claims.NoticeVi;
                if (isConfirmation)
                {
                    s.PlanConfirmedHubUtc = claims.HubUtc.UtcDateTime;
                    s.PlanConfirmedMachine = claims.Machine;
                }

                if (canClearWithdrawn)
                {
                    s.WithdrawnLicences.RemoveAll(id => string.Equals(id, claims.LicenceId, StringComparison.Ordinal));
                }
            }

            if (retireNow)
            {
                RememberLegacyRetired(s, claims.LicenceId);
            }
        });

        return new LicenceHeartbeatResult(
            Sent: true,
            Verified: true,
            Status: effectiveStatus,
            WithdrawnExtras: effectiveWithdrawn,
            AllowedConcurrentBoots: claims.AllowedConcurrentBoots,
            ObservedConcurrentBoots: claims.ObservedConcurrentBoots,
            ConcurrentFlag: claims.ConcurrentFlag,
            LegacyMoved: claims.LegacyMoved,
            LegacyRetired: retireLegacy,
            NoticeEn: claims.NoticeEn,
            NoticeVi: claims.NoticeVi,
            MigratedLicence: claims.MigratedLicence,
            HubUtc: claims.HubUtc,
            Error: string.Empty,
            LicenceId: claims.LicenceId,
            Revision: claims.Revision);
    }

    private static LicenceHeartbeatResult Skipped(string reason)
        => new(false, false, null, false, 1, 0, false, false, false, null, null, null, null, reason);

    private static IReadOnlyList<byte[]> ResolveHeartbeatKeys()
    {
        var testKey = Volatile.Read(ref _testHeartbeatPublicKeyPem);
        if (testKey is { Length: > 0 })
        {
            return [testKey];
        }

        var keys = new List<byte[]>();
        if (IntegrityVerifier.LoadEmbeddedLicenceKeyPem() is { Length: > 0 } licenceKey)
        {
            keys.Add(licenceKey);
        }

        if (IntegrityVerifier.LoadEmbeddedPublicKeyPem() is { Length: > 0 } buildKey)
        {
            keys.Add(buildKey);
        }

        return keys;
    }

    private static bool LocalLicenceReportsMachineMismatch(
        string licenceText,
        string machine,
        string? legacyMachine,
        IReadOnlyList<byte[]> keys,
        DateTime nowUtc,
        string licenceId)
    {
        var bytes = Encoding.UTF8.GetBytes(licenceText);
        var today = DateOnly.FromDateTime(nowUtc);
        var retired = IsLegacyRetired(licenceId);
        foreach (var key in keys)
        {
            if (key.Length == 0)
            {
                continue;
            }

            var result = SecurityLicenseParser.Verify(bytes, key, machine, today, legacyMachine, season: null, legacyRetired: retired);
            if (result.Status == LicenseValidationStatus.MachineMismatch)
            {
                return true;
            }

            if (result.IsValid)
            {
                return false;
            }
        }

        return false;
    }

    private static int? ExtractRetryAfterSeconds(string rawJson, HttpResponseMessage response)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("retryAfterSeconds", out var el)
                && el.ValueKind == JsonValueKind.Number
                && el.TryGetInt32(out var secs)
                && secs > 0)
            {
                return Math.Min(secs, 86400);
            }
        }
        catch (JsonException)
        {
        }

        if (response.Headers.RetryAfter?.Delta is { } delta && delta.TotalSeconds >= 1)
        {
            return (int)Math.Min(Math.Ceiling(delta.TotalSeconds), 86400);
        }

        return null;
    }

    private static string? ExtractErrorString(string rawJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("error", out var el)
                && el.ValueKind == JsonValueKind.String
                ? el.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void ResetHeartbeatTestState()
    {
        Volatile.Write(ref _testHeartbeatPublicKeyPem, null);
        Volatile.Write(ref _bootIdOverrideForTests, null);
    }
}
