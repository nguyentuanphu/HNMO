// <copyright file="HolidayOptInApplier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.MapStudio;
using HNMO.Interfaces.LiveReload;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Signed Holiday and Seasonal event pack payload (<c>HNMO-SEASONAL-PACK-V1\n</c>).
/// </summary>
public sealed class SeasonalPackPayload
{
    /// <summary>Initializes a new instance of the <see cref="SeasonalPackPayload"/> class.</summary>
    public SeasonalPackPayload()
    {
    }

    /// <summary>Gets or sets the holiday preset identifier (for example <c>tet-lanterns</c> or <c>christmas-snow</c>).</summary>
    [JsonPropertyName("holidayId")]
    public string HolidayId { get; set; } = string.Empty;

    /// <summary>Gets or sets the monotonic revision.</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>Gets or sets the UTC issuance timestamp.</summary>
    [JsonPropertyName("issuedAtUtc")]
    public DateTimeOffset IssuedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC lease expiration timestamp.</summary>
    [JsonPropertyName("expiresAtUtc")]
    public DateTimeOffset ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the holiday schedule start UTC timestamp.</summary>
    [JsonPropertyName("startUtc")]
    public DateTimeOffset StartUtc { get; set; }

    /// <summary>Gets or sets the holiday schedule end UTC timestamp (auto-reverts past this time).</summary>
    [JsonPropertyName("endUtc")]
    public DateTimeOffset EndUtc { get; set; }

    /// <summary>Gets or sets the anti-replay nonce.</summary>
    [JsonPropertyName("nonce")]
    public string Nonce { get; set; } = string.Empty;

    /// <summary>Gets or sets the weather overrides for the holiday.</summary>
    [JsonPropertyName("weatherOverrides")]
    public List<SignedWeatherEntry> WeatherOverrides { get; set; } = new();

    /// <summary>Gets or sets the holiday boss/invasion spawns.</summary>
    [JsonPropertyName("holidayInvasions")]
    public List<SignedInvasionDefinition> HolidayInvasions { get; set; } = new();

    /// <summary>Gets or sets the holiday EXP multiplier (1.0 = no change).</summary>
    [JsonPropertyName("experienceMultiplier")]
    public double ExperienceMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets the holiday item drop multiplier (1.0 = no change).</summary>
    [JsonPropertyName("itemDropMultiplier")]
    public double ItemDropMultiplier { get; set; } = 1.0;

    /// <summary>Gets or sets the holiday Zen drop multiplier (1.0 = no change).</summary>
    [JsonPropertyName("zenDropMultiplier")]
    public double ZenDropMultiplier { get; set; } = 1.0;
}

/// <summary>
/// Immutable in-memory snapshot for an active holiday pack or vanilla fallback.
/// </summary>
public sealed class HolidayPackSnapshot
{
    /// <summary>Initializes a new instance of the <see cref="HolidayPackSnapshot"/> class.</summary>
    public HolidayPackSnapshot()
    {
    }

    /// <summary>Gets or sets the target season key.</summary>
    [JsonPropertyName("realmKey")]
    public string RealmKey { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the holiday pack is currently active.</summary>
    [JsonPropertyName("isActive")]
    public bool IsActive { get; set; }

    /// <summary>Gets or sets the active revision (<c>0</c> when vanilla).</summary>
    [JsonPropertyName("revision")]
    public long Revision { get; set; }

    /// <summary>Gets or sets the verified payload when active; <c>null</c> when reverted.</summary>
    [JsonPropertyName("payload")]
    public SeasonalPackPayload? Payload { get; set; }

    /// <summary>Gets or sets the localized English status.</summary>
    [JsonPropertyName("statusEn")]
    public string StatusEn { get; set; } = "Vanilla schedule active.";

    /// <summary>Gets or sets the localized Vietnamese status.</summary>
    [JsonPropertyName("statusVi")]
    public string StatusVi { get; set; } = "Đang dùng lịch sự kiện mặc định.";

    /// <summary>Creates a clean vanilla fallback snapshot.</summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="statusEn">Localized English status.</param>
    /// <param name="statusVi">Localized Vietnamese status.</param>
    /// <returns>A vanilla <see cref="HolidayPackSnapshot"/>.</returns>
    public static HolidayPackSnapshot Vanilla(
        string realmKey,
        string statusEn = "Reverted to vanilla schedule.",
        string statusVi = "Đã khôi phục lịch sự kiện mặc định.")
        => new()
        {
            RealmKey = realmKey,
            IsActive = false,
            Revision = 0,
            Payload = null,
            StatusEn = statusEn,
            StatusVi = statusVi,
        };
}

/// <summary>
/// Fail-closed Ed25519 verifier and <see cref="ILiveConfigDomainHook"/> applier for
/// <c>HNMO-SEASONAL-PACK-V1\n</c> holiday packs, requiring explicit <c>hostOptIn == true</c>
/// and auto-reverting past <c>endUtc</c>.
/// </summary>
public sealed class HolidayOptInApplier : ILiveConfigDomainHook
{
    /// <summary>Maximum UTF-8 byte size for a seasonal pack envelope (32 KB).</summary>
    public const int MaxEnvelopeBytes = 32_768;

    private static readonly HashSet<string> AllowedWeatherModes = new(StringComparer.Ordinal)
    {
        "none",
        "snow",
        "rain",
        "sunset",
        "night",
        "festival_lanterns",
    };

    private readonly Func<string, long, CancellationToken, ValueTask<(byte[] EnvelopeUtf8, SignedPackVerificationContext Context)>>? _loader;

    /// <summary>
    /// Initializes a new instance of the <see cref="HolidayOptInApplier"/> class.
    /// </summary>
    /// <param name="loader">Optional envelope and context loader for hot-reload.</param>
    public HolidayOptInApplier(
        Func<string, long, CancellationToken, ValueTask<(byte[] EnvelopeUtf8, SignedPackVerificationContext Context)>>? loader = null)
    {
        this._loader = loader;
    }

    /// <inheritdoc />
    public LiveReloadDomain Domain => LiveReloadDomain.EventsAndRewards;

    /// <summary>Gets the atomic <see cref="Volatile"/> snapshot store for holiday packs.</summary>
    public AtomicSnapshotStore<HolidayPackSnapshot> Store { get; } = new();

    /// <summary>
    /// Reloads and re-verifies a raw <c>HNMO-SEASONAL-PACK-V1\n</c> envelope from disk and persists monotonic <c>ClockHighWaterUtc</c>.
    /// </summary>
    /// <param name="envelopeFilePath">Path to the signed envelope JSON file on disk.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="clockHighWaterPath">Optional path to persist monotonic <c>ClockHighWaterUtc</c>.</param>
    /// <param name="allowedClassicMonsterIds">Optional Classic 0.97d monster ID allowlist.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<SeasonalPackPayload> ReloadFromDisk(
        string envelopeFilePath,
        SignedPackVerificationContext context,
        string? clockHighWaterPath = null,
        IReadOnlySet<int>? allowedClassicMonsterIds = null)
        => SignedMapPackVerifier.VerifyFromDiskCore(
            envelopeFilePath,
            context,
            clockHighWaterPath,
            bytes => Verify(bytes, context, allowedClassicMonsterIds));

    /// <summary>
    /// Verifies a Hub-signed <c>HNMO-SEASONAL-PACK-V1\n</c> pack with mandatory <c>hostOptIn == true</c>,
    /// <c>startUtc..endUtc</c> window, and Classic 0.97d bounds.
    /// </summary>
    /// <param name="envelopeUtf8">Raw UTF-8 JSON envelope bytes.</param>
    /// <param name="context">Host verification context.</param>
    /// <param name="allowedClassicMonsterIds">Optional Classic 0.97d monster ID allowlist.</param>
    /// <returns>Fail-closed verification result.</returns>
    public static SignedPackVerificationResult<SeasonalPackPayload> Verify(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context,
        IReadOnlySet<int>? allowedClassicMonsterIds = null)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (!SignedMapPackVerifier.TryVerifyEnvelopeSignature<SeasonalPackPayload>(
                envelopeUtf8,
                MaxEnvelopeBytes,
                SignedStudioDomains.SeasonalPackDomain,
                SignedStudioDomains.SeasonalPackPrefix,
                expectedSchemaVersion: 1,
                context,
                out var payload,
                out var failure))
        {
            return failure!;
        }

        if (payload is null || string.IsNullOrWhiteSpace(payload.HolidayId))
        {
            return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                SignedEnvelopeStatus.Malformed,
                "HOLIDAY_PAYLOAD_INVALID",
                "Seasonal pack payload is missing or invalid; reverted to defaults.",
                "Dữ liệu gói sự kiện mùa không hợp lệ; đã khôi phục mặc định.");
        }

        if (!context.VerifiedPolicySwitches.TryGetValue("hub-brain:holiday-scheduler", out var enabled) || !enabled)
        {
            return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                SignedEnvelopeStatus.FeatureDisabled,
                "HOLIDAY_HUB_SWITCH_OFF",
                "Holiday scheduler is disabled by Hub policy; reverted to defaults.",
                "Lịch sự kiện mùa đang tắt bởi chính sách Hub; đã khôi phục mặc định.");
        }

        if (!context.HostOptIn)
        {
            return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                SignedEnvelopeStatus.OptInRequired,
                "HOLIDAY_HOST_OPT_IN_REQUIRED",
                "Holiday scheduler requires explicit host opt-in; keeping defaults.",
                "Lịch sự kiện mùa yêu cầu host chủ động bật tham gia; giữ mặc định.");
        }

        if (!SignedMapPackVerifier.TryValidateFreshnessAndReplay(
                payload.IssuedAtUtc,
                payload.ExpiresAtUtc,
                payload.Revision,
                payload.Nonce,
                context,
                out var freshnessFailure))
        {
            return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                freshnessFailure!.Value.Status,
                freshnessFailure.Value.ErrorCode,
                freshnessFailure.Value.MessageEn,
                freshnessFailure.Value.MessageVi);
        }

        if (payload.EndUtc <= payload.StartUtc || context.NowUtc < payload.StartUtc || context.NowUtc >= payload.EndUtc)
        {
            return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                SignedEnvelopeStatus.Expired,
                "HOLIDAY_OUTSIDE_WINDOW",
                "Holiday event window has ended or not yet started; reverted to defaults.",
                "Sự kiện mùa đã kết thúc hoặc chưa bắt đầu; đã khôi phục mặc định.");
        }

        if (!SignedMapPackVerifier.IsFiniteInRange(payload.ExperienceMultiplier, 0.1, 10.0)
            || !SignedMapPackVerifier.IsFiniteInRange(payload.ItemDropMultiplier, 0.1, 10.0)
            || !SignedMapPackVerifier.IsFiniteInRange(payload.ZenDropMultiplier, 0.1, 10.0))
        {
            return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                SignedEnvelopeStatus.BoundsViolation,
                "HOLIDAY_RATES_INVALID",
                "Holiday EXP or drop multipliers are out of bounds; reverted to defaults.",
                "Hệ số EXP hoặc rơi đồ sự kiện vượt giới hạn; đã khôi phục mặc định.");
        }

        var isClassic = LiveConfigReloadService.IsClassicTarget(context.RealmKey)
            || string.Equals(context.SeasonCode.Trim(), "classic", StringComparison.OrdinalIgnoreCase);

        foreach (var weather in payload.WeatherOverrides)
        {
            if (weather is null
                || weather.MapId is < 0 or > 255
                || !AllowedWeatherModes.Contains(weather.WeatherMode)
                || !SignedMapPackVerifier.IsFiniteInRange(weather.Intensity, 0.1, 1.0))
            {
                return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "HOLIDAY_WEATHER_INVALID",
                    "Holiday weather entry is invalid; reverted to defaults.",
                    "Cấu hình thời tiết sự kiện không hợp lệ; đã khôi phục mặc định.");
            }

            if (isClassic && weather.MapId > SignedMapPackVerifier.MaxClassicMapId)
            {
                return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                    SignedEnvelopeStatus.ClassicPurityViolation,
                    "HOLIDAY_CLASSIC_MAP_BLOCKED",
                    "Holiday weather targets a non-Classic map; reverted to defaults.",
                    "Thời tiết sự kiện vượt giới hạn bản đồ Classic 0.97d; đã khôi phục mặc định.");
            }
        }

        foreach (var inv in payload.HolidayInvasions)
        {
            if (inv is null
                || inv.MonsterId < 0
                || !SignedMapPackVerifier.IsFiniteInRange(inv.Scale, 1.0, 2.0)
                || inv.SpawnCount is < 1 or > 30
                || inv.MapId is < 0 or > 255)
            {
                return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                    SignedEnvelopeStatus.BoundsViolation,
                    "HOLIDAY_INVASION_INVALID",
                    "Holiday invasion bounds are invalid; reverted to defaults.",
                    "Thông số quái sự kiện không hợp lệ; đã khôi phục mặc định.");
            }

            if (isClassic && (inv.MapId > SignedMapPackVerifier.MaxClassicMapId
                || (allowedClassicMonsterIds is not null && !allowedClassicMonsterIds.Contains(inv.MonsterId))))
            {
                return SignedPackVerificationResult<SeasonalPackPayload>.Fail(
                    SignedEnvelopeStatus.ClassicPurityViolation,
                    "HOLIDAY_CLASSIC_MONSTER_BLOCKED",
                    "Holiday invasion violated Classic 0.97d purity rules; reverted to defaults.",
                    "Quái sự kiện vi phạm quy tắc Classic 0.97d; đã khôi phục mặc định.");
            }
        }

        context.ConsumedNonces?.Add(payload.Nonce.Trim());

        return SignedPackVerificationResult<SeasonalPackPayload>.Success(
            payload,
            $"Holiday '{payload.HolidayId}' active (rev #{payload.Revision}).",
            $"Sự kiện '{payload.HolidayId}' đang hoạt động (bản #{payload.Revision}).");
    }

    /// <summary>
    /// Gets the active snapshot for <paramref name="realmKey"/>, auto-reverting to vanilla if <c>endUtc</c> has passed.
    /// </summary>
    /// <param name="realmKey">The target season key.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>The active <see cref="HolidayPackSnapshot"/> or vanilla fallback.</returns>
    public HolidayPackSnapshot GetActiveOrVanilla(string realmKey, DateTimeOffset nowUtc)
    {
        var snapshot = this.Store.GetSnapshot(realmKey);
        if (snapshot is null || !snapshot.IsActive || snapshot.Payload is null)
        {
            return snapshot ?? HolidayPackSnapshot.Vanilla(realmKey);
        }

        if (nowUtc >= snapshot.Payload.EndUtc || nowUtc >= snapshot.Payload.ExpiresAtUtc)
        {
            var reverted = HolidayPackSnapshot.Vanilla(
                realmKey,
                "Holiday schedule ended; reverted to vanilla.",
                "Sự kiện mùa đã kết thúc; đã khôi phục mặc định.");
            this.Store.Swap(realmKey, reverted);
            return reverted;
        }

        return snapshot;
    }

    /// <inheritdoc />
    public async ValueTask ApplyAsync(string realmKey, long revision, CancellationToken cancellationToken = default)
    {
        if (this._loader is null)
        {
            this.Store.Swap(realmKey, HolidayPackSnapshot.Vanilla(realmKey));
            return;
        }

        var (envelopeUtf8, context) = await this._loader(realmKey, revision, cancellationToken).ConfigureAwait(false);
        var result = Verify(envelopeUtf8, context);
        if (!result.IsValid || result.Payload is null)
        {
            this.Store.Swap(realmKey, HolidayPackSnapshot.Vanilla(realmKey, result.MessageEn, result.MessageVi));
            return;
        }

        this.Store.Swap(
            realmKey,
            new HolidayPackSnapshot
            {
                RealmKey = realmKey,
                IsActive = true,
                Revision = result.Payload.Revision,
                Payload = result.Payload,
                StatusEn = result.MessageEn,
                StatusVi = result.MessageVi,
            });
    }
}
