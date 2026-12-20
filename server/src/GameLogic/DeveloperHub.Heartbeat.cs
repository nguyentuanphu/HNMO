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
        string Error);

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
        if (state.HeartbeatNextUtc is { } next && nowUtc < next)
        {
            return false;
        }

        var last = state.LastHeartbeatUtc;
        return last is null || nowUtc - last.Value >= HeartbeatInterval;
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
        if (ReadState().RetiredLegacyLicenceIds.Contains(id))
        {
            return true;
        }

        var machine = MachineId.Length > 0 ? MachineId : HostMachineIdentity.MachineId;
        var hw = LicenceHighWaterStore.Read(id, machine);
        return hw.IsValid && hw.Record?.LegacyRetired == true;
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
        var sentAtUtc = DateTimeOffset.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

        var proofMessage = LicenceHeartbeatVerifier.BuildProofMessage(licenceId, machine, legacyMachine, bootId, sentAtUtc, hasRealMachineId);
        var proof = LicenceBeatKeyStore.SignProof(machine, proofMessage);
        if (proof is null)
        {
            return Skipped("proof-key-unavailable");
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
                ["pubKeySpki"] = proof.Value.PubKeySpkiBase64,
                ["signature"] = proof.Value.SignatureBase64,
            },
        };
        if (legacyMachine is not null)
        {
            body["legacyMachine"] = legacyMachine;
        }

        try
        {
            using var response = await (client ?? DefaultClient)
                .PostAsJsonAsync(endpoint, body, cancellationToken)
                .ConfigureAwait(false);
            var now = DateTime.UtcNow;
            var rawJson = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var keys = ResolveHeartbeatKeys();
            var existingHw = LicenceHighWaterStore.Read(licenceId, machine);
            var persistedHubUtc = existingHw.IsValid ? existingHw.Record?.LastHubUtc : null;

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
                    return ApplyVerifiedHeartbeatLease(licenceText, existingHw, rejectedClaims, now);
                }

                var err = ExtractErrorString(rawJson);
                var localMismatch = string.Equals(err, "machine-mismatch", StringComparison.Ordinal)
                    && LocalLicenceReportsMachineMismatch(licenceText, machine, legacyMachine, keys, now, licenceId);
                ChangeState(s =>
                {
                    s.FirstHubUnreachableUtc ??= now;
                    if (localMismatch)
                    {
                        s.HeartbeatStatus = "machine-mismatch";
                        s.HeartbeatNoticeEn = "This server plan is bound to another computer. Nothing has been stopped; the server continues with the Free 10-player limit and all features.";
                        s.HeartbeatNoticeVi = "Gói máy chủ này được gắn với một máy tính khác. Không có gì bị dừng; máy chủ vẫn chạy ở giới hạn Miễn phí 10 người chơi với đầy đủ tính năng.";
                    }
                });
                return new LicenceHeartbeatResult(true, false, localMismatch ? "machine-mismatch" : null, false, 1, 0, false, false, false, null, null, null, null, err ?? "forbidden");
            }

            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable)
            {
                var retryAfterSeconds = ExtractRetryAfterSeconds(rawJson, response);
                ChangeState(s =>
                {
                    s.FirstHubUnreachableUtc ??= now;
                    if (retryAfterSeconds is { } secs)
                    {
                        s.HeartbeatNextUtc = now.AddSeconds(secs);
                    }
                });
                return new LicenceHeartbeatResult(true, false, null, false, 1, 0, false, false, false, null, null, null, null, $"http-{(int)response.StatusCode}");
            }

            if (!response.IsSuccessStatusCode)
            {
                ChangeState(s => s.FirstHubUnreachableUtc ??= now);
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
                ChangeState(s => s.FirstHubUnreachableUtc ??= now);
                return new LicenceHeartbeatResult(true, false, null, false, 1, 0, false, false, false, null, null, null, null, validation.Status.ToString());
            }

            return ApplyVerifiedHeartbeatLease(licenceText, existingHw, claims, now);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            var now = DateTime.UtcNow;
            ChangeState(s => s.FirstHubUnreachableUtc ??= now);
            return new LicenceHeartbeatResult(false, false, null, false, 1, 0, false, false, false, null, null, null, null, ex.Message);
        }
    }

    private static LicenceHeartbeatResult ApplyVerifiedHeartbeatLease(
        string licenceText,
        LicenceHighWaterStore.LicenceHighWaterReadResult existingHw,
        LicenceHeartbeatClaims claims,
        DateTime now)
    {
        _ = licenceText;
        var retireLegacy = claims.LegacyRetired || string.Equals(claims.Status, "legacy-rejected", StringComparison.Ordinal);
        var claimsHubUtc = claims.HubUtc.ToUniversalTime();
        var hwAdvanced = LicenceHighWaterStore.TryAdvance(
            claims.LicenceId,
            claims.Machine,
            claims.HubUtc,
            claims.WithdrawnExtras,
            retireLegacy,
            claims.Revision);
        var hwAllowsClear = !claims.WithdrawnExtras
            && (!existingHw.Exists || (existingHw.IsValid
                && existingHw.Record is { } prevHw
                && claims.Revision > prevHw.LastRevision
                && claimsHubUtc >= prevHw.LastHubUtc.ToUniversalTime()));
        var effectiveWithdrawn = claims.WithdrawnExtras;
        var effectiveStatus = claims.Status;

        ChangeState(s =>
        {
            var prevRevision = s.HeartbeatRevision;
            var prevHubUtc = s.LastHeartbeatHubUtc is { } lastHub
                ? new DateTimeOffset(DateTime.SpecifyKind(lastHub, DateTimeKind.Utc), TimeSpan.Zero)
                : (DateTimeOffset?)null;
            var canClearWithdrawn = hwAdvanced
                && hwAllowsClear
                && claims.Revision > prevRevision
                && (prevHubUtc is null || claimsHubUtc >= prevHubUtc.Value);
            var wasWithdrawn = s.WithdrawnLicences.Contains(claims.LicenceId)
                || s.HeartbeatWithdrawnExtras
                || existingHw.Record?.WithdrawnExtras == true;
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
                if (canClearWithdrawn)
                {
                    s.WithdrawnLicences.RemoveAll(id => string.Equals(id, claims.LicenceId, StringComparison.Ordinal));
                }
            }

            if (retireLegacy && !s.RetiredLegacyLicenceIds.Contains(claims.LicenceId))
            {
                s.RetiredLegacyLicenceIds.Add(claims.LicenceId);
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
            Error: string.Empty);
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
