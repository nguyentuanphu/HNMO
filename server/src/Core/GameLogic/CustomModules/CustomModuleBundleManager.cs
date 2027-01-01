// <copyright file="CustomModuleBundleManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic.Seasons;

/// <summary>
/// Validates, verifies, atomically hot-reloads, and evaluates the five optional signed custom cosmetic &amp; PvM module packs.
/// Fails closed with bilingual EN/VI reasons and never disconnects players.
/// </summary>
public sealed class CustomModuleBundleManager
{
    /// <summary>Maximum raw signed envelope size in bytes (32 KB).</summary>
    public const int MaxEnvelopeBytes = 32 * 1024;

    /// <summary>Maximum UTF-8 byte size for each client-delivered slice (strictly under 5 KB = 5,120 bytes).</summary>
    public const int MaxClientSliceBytes = 5_119;

    /// <summary>Maximum UTF-8 byte size for the serialized shader tint bundle config (strictly under 5,120 bytes).</summary>
    public const int MaxTintBundleBytes = 5_119;

    /// <summary>Maximum UTF-8 byte size for the server-only invasion slice (16 KB).</summary>
    public const int MaxInvasionSliceBytes = 16 * 1024;

    /// <summary>Maximum titles allowed in bundle config.</summary>
    public const int MaxTitlesCap = 64;

    /// <summary>Maximum shader tint presets.</summary>
    public const int MaxShaderTintsCap = 32;

    /// <summary>Maximum weather/festival entries.</summary>
    public const int MaxWeatherEntriesCap = 64;

    /// <summary>Maximum PvM ranks permitted in a signed pack.</summary>
    public const int MaxSignedPvmRanks = 12;

    /// <summary>Maximum PvM ranks permitted in bundle config.</summary>
    public const int MaxConfigPvmRanks = 50;

    /// <summary>Maximum PvM damage bonus percent.</summary>
    public const double MaxPvmDamageBonusPercent = 10.0;

    /// <summary>Maximum PvM defense bonus percent.</summary>
    public const double MaxPvmDefenseBonusPercent = 10.0;

    /// <summary>Maximum PvM experience bonus percent.</summary>
    public const double MaxPvmExperienceBonusPercent = 15.0;

    /// <summary>Maximum transform ring duration in seconds.</summary>
    public const int MaxTransformRingDurationSeconds = 3_600;

    /// <summary>Maximum spawn count per invasion wave.</summary>
    public const int MaxInvasionWaveSpawns = 30;

    /// <summary>Maximum concurrent invasion spawns across the bundle.</summary>
    public const int MaxConcurrentInvasionSpawnsCap = 200;

    /// <summary>Minimum invasion respawn interval in seconds.</summary>
    public const int MinInvasionRespawnSeconds = 10;

    /// <summary>Maximum invasion respawn interval in seconds.</summary>
    public const int MaxInvasionRespawnSeconds = 86_400;

    /// <summary>Maximum spawn radius.</summary>
    public const byte MaxInvasionRadius = 30;

    /// <summary>Maximum drops allowed per invasion kill.</summary>
    public const int MaxDropsPerKill = 10;

    /// <summary>Maximum map number allowed in Classic 0.97d mode.</summary>
    public const byte ClassicMaxMapNumber = 16;

    private const byte ZenItemGroup = 14;
    private const short ZenItemNumber = 15;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly RealmKind _realm;
    private readonly string _expectedHostId;
    private readonly CustomModuleBundleConfig _config;
    private readonly Func<ReadOnlySpan<byte>, ReadOnlySpan<byte>, bool>? _signatureVerifier;
    private readonly IClock _clock;
    private readonly Lock _reloadGate = new();
    private readonly HashSet<string> _consumedNonces = new(StringComparer.Ordinal);
    private long _highWaterRevision;
    private DateTime _highWaterUtc;
    private CustomModuleSnapshot _snapshot = CustomModuleSnapshot.Empty;

    /// <summary>Initializes a new instance of the <see cref="CustomModuleBundleManager"/> class with all five modules off by default.</summary>
    /// <param name="realm">The realm kind.</param>
    /// <param name="expectedHostId">Expected host identifier bound in signed envelopes.</param>
    /// <param name="config">Optional local host configuration.</param>
    /// <param name="signatureVerifier">Optional detached signature verifier (when <c>null</c>, every reload fails closed).</param>
    /// <param name="clock">Optional clock; defaults to <see cref="SystemClock.Instance"/>.</param>
    public CustomModuleBundleManager(
        RealmKind realm,
        string expectedHostId = "",
        CustomModuleBundleConfig? config = null,
        Func<ReadOnlySpan<byte>, ReadOnlySpan<byte>, bool>? signatureVerifier = null,
        IClock? clock = null)
    {
        this._realm = realm;
        this._expectedHostId = expectedHostId;
        this._config = config ?? new CustomModuleBundleConfig();
        this._signatureVerifier = signatureVerifier;
        this._clock = clock ?? SystemClock.Instance;
    }

    /// <summary>Gets the currently active validated snapshot (never <c>null</c>; starts <see cref="CustomModuleSnapshot.Empty"/>).</summary>
    public CustomModuleSnapshot Current => Volatile.Read(ref this._snapshot);

    /// <summary>Gets or sets an optional provider returning a player's PvM points for rank evaluation. Defaults to <c>null</c> (0 points).</summary>
    public Func<Player, long>? PvmPointsProvider { get; set; }

    /// <summary>Computes the canonical lowercase SHA-256 hex digest of a <see cref="CustomModulePackData"/> payload.</summary>
    /// <param name="data">The pack data payload.</param>
    /// <returns>The lowercase SHA-256 hex string.</returns>
    public static string ComputeDataHash(CustomModulePackData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(data, JsonOptions);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    /// <summary>Serializes a <see cref="CustomModuleEnvelope"/> using canonical camelCase JSON options.</summary>
    /// <param name="envelope">The envelope to serialize.</param>
    /// <returns>The UTF-8 JSON bytes.</returns>
    public static byte[] SerializeEnvelope(CustomModuleEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        return JsonSerializer.SerializeToUtf8Bytes(envelope, JsonOptions);
    }

    /// <summary>Creates an ECDSA P-256 SHA-256 detached signature verifier delegate from a public key.</summary>
    /// <param name="publicKey">The ECDSA public key.</param>
    /// <returns>A verifier delegate returning <c>true</c> only for valid signatures.</returns>
    public static Func<ReadOnlySpan<byte>, ReadOnlySpan<byte>, bool> CreateEcdsaVerifier(ECDsa publicKey)
    {
        ArgumentNullException.ThrowIfNull(publicKey);
        return (payload, signature) =>
        {
            if (signature.IsEmpty)
            {
                return false;
            }

            try
            {
                return publicKey.VerifyData(payload, signature, HashAlgorithmName.SHA256);
            }
            catch (CryptographicException)
            {
                return false;
            }
        };
    }

    /// <summary>Re-reads and re-verifies the raw signed envelope and detached signature directly from disk (never trusting an unsigned cache).</summary>
    /// <param name="envelopePath">Path to the signed envelope JSON file.</param>
    /// <param name="signaturePath">Path to the detached signature file.</param>
    /// <param name="classicAllowedMonsters">Optional Classic-mode allowlisted monster numbers overriding <see cref="CustomModuleBundleConfig.ClassicAllowedMonsters"/>.</param>
    /// <returns>The validation and swap result.</returns>
    public CustomModuleValidationResult ReloadFromFiles(
        string envelopePath,
        string signaturePath,
        IReadOnlySet<short>? classicAllowedMonsters = null)
    {
        if (string.IsNullOrWhiteSpace(envelopePath) || !File.Exists(envelopePath))
        {
            return this.Fail("envelopeMissing", "Signed custom module envelope file is missing.", "Thiếu tệp gói mô-đun tùy chỉnh đã ký.");
        }

        if (string.IsNullOrWhiteSpace(signaturePath) || !File.Exists(signaturePath))
        {
            return this.Fail("signatureMissing", "Detached signature file for custom module envelope is missing.", "Thiếu tệp chữ ký tách rời của gói mô-đun tùy chỉnh.");
        }

        try
        {
            var envelopeInfo = new FileInfo(envelopePath);
            if (envelopeInfo.Length > MaxEnvelopeBytes)
            {
                return this.Fail("envelopeSize", $"Envelope exceeds the {MaxEnvelopeBytes}-byte limit.", $"Gói vượt quá giới hạn {MaxEnvelopeBytes} byte.");
            }

            var envelopeBytes = File.ReadAllBytes(envelopePath);
            var signatureBytes = File.ReadAllBytes(signaturePath);
            return this.ReloadFromSignedBytes(envelopeBytes, signatureBytes, classicAllowedMonsters);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return this.Fail("ioError", "Could not read signed custom module envelope from disk.", "Không thể đọc gói mô-đun tùy chỉnh đã ký từ đĩa.");
        }
    }

    /// <summary>Verifies raw signed envelope bytes and atomically swaps them into memory if every check passes.</summary>
    /// <param name="envelopeBytes">Raw UTF-8 signed envelope bytes.</param>
    /// <param name="signatureBytes">Detached signature bytes.</param>
    /// <param name="classicAllowedMonsters">Optional Classic-mode allowlisted monster numbers.</param>
    /// <returns>The validation and swap result.</returns>
    public CustomModuleValidationResult ReloadFromSignedBytes(
        ReadOnlySpan<byte> envelopeBytes,
        ReadOnlySpan<byte> signatureBytes,
        IReadOnlySet<short>? classicAllowedMonsters = null)
    {
        if (envelopeBytes.IsEmpty || envelopeBytes.Length > MaxEnvelopeBytes)
        {
            return this.Fail("envelopeSize", $"Envelope size must be between 1 and {MaxEnvelopeBytes} bytes.", $"Kích thước gói phải từ 1 đến {MaxEnvelopeBytes} byte.");
        }

        if (this._signatureVerifier is null)
        {
            return this.Fail("verifierMissing", "No signature verifier is configured; unsigned custom module bundles are rejected.", "Chưa cấu hình trình xác minh chữ ký; gói chưa ký bị từ chối.");
        }

        if (!this._signatureVerifier(envelopeBytes, signatureBytes))
        {
            return this.Fail("badSignature", "Envelope signature verification failed.", "Xác minh chữ ký gói mô-đun thất bại.");
        }

        CustomModuleEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<CustomModuleEnvelope>(envelopeBytes, JsonOptions);
        }
        catch (JsonException)
        {
            return this.Fail("invalidJson", "Signed envelope JSON could not be parsed.", "Không thể đọc định dạng JSON của gói đã ký.");
        }

        if (envelope is null)
        {
            return this.Fail("invalidEnvelope", "Signed envelope is empty.", "Gói đã ký bị rỗng.");
        }

        return this.ValidateAndSwap(envelope, classicAllowedMonsters);
    }

    /// <summary>Evaluates PvM rank bonuses and transform ring allowance. Strictly zero and suppressed in every PvP context.</summary>
    /// <param name="combatContext">The combat mode.</param>
    /// <param name="playerPvmPoints">The player's PvM points.</param>
    /// <param name="playerLevel">The player's level (clamped to the Classic cap in Classic mode).</param>
    /// <param name="usingTransformRing">Whether the player is attempting to use a fun transform ring.</param>
    /// <returns>Effective bonuses; strictly <see cref="CustomModuleCombatBonuses.Zero"/> in all PvP modes.</returns>
    public CustomModuleCombatBonuses EvaluateCombatBonuses(
        CustomModuleCombatContext combatContext,
        long playerPvmPoints,
        int playerLevel,
        bool usingTransformRing = false)
    {
        if (combatContext != CustomModuleCombatContext.PvM)
        {
            return CustomModuleCombatBonuses.Zero;
        }

        var active = this.Current;
        if (!active.EffectiveSwitches.PvmRanksAndTransformRings)
        {
            return CustomModuleCombatBonuses.Zero;
        }

        var caps = SeasonRegistry.Get(this._realm);
        var effectiveLevel = caps.IsClassic ? Math.Clamp(playerLevel, 1, caps.MaximumNormalLevel) : playerLevel;
        if (effectiveLevel <= 0)
        {
            return CustomModuleCombatBonuses.Zero;
        }

        var bestTier = active.Data.PvmRanks
            .Where(t => !t.AllowPvpBonus && t.MinPvmPoints <= playerPvmPoints)
            .OrderByDescending(static t => t.MinPvmPoints)
            .FirstOrDefault();

        var dmg = bestTier is null ? 0 : Math.Clamp(bestTier.PvmDamageBonusPercent, 0, MaxPvmDamageBonusPercent);
        var def = bestTier is null ? 0 : Math.Clamp(bestTier.PvmDefenseBonusPercent, 0, MaxPvmDefenseBonusPercent);
        var exp = bestTier is null ? 0 : Math.Clamp(bestTier.PvmExperienceBonusPercent, 0, MaxPvmExperienceBonusPercent);
        var ringAllowed = usingTransformRing && active.Data.TransformRings.Any(static r => !r.HasPvpAdvantage);
        return new CustomModuleCombatBonuses(dmg, def, exp, ringAllowed);
    }

    /// <summary>Builds the sanitized, bounded client slice for the current snapshot, failing closed to an empty disabled slice when inactive or expired.</summary>
    /// <param name="nowUtc">Optional UTC timestamp override; defaults to the configured clock.</param>
    /// <returns>The client slice.</returns>
    public CustomModuleClientSlice BuildClientSlice(DateTime? nowUtc = null)
    {
        var effectiveNow = ToUtc(nowUtc ?? this._clock.UtcNow);
        var active = this.Current;
        var realmKey = SeasonRegistry.ToFeatureSeasonKey(this._realm);
        if (!active.IsLoaded)
        {
            return CustomModuleClientSlice.Disabled(realmKey);
        }

        if (active.ExpiresAtUtc is { } exp && effectiveNow >= ToUtc(exp))
        {
            return CustomModuleClientSlice.Disabled(realmKey);
        }

        var sw = active.EffectiveSwitches;
        if (!sw.TitlesAndCrestGlow
            && !sw.ShaderTints
            && !sw.CustomInvasions
            && !sw.WeatherAndFestivals
            && !sw.PvmRanksAndTransformRings)
        {
            return CustomModuleClientSlice.Disabled(realmKey);
        }

        IReadOnlyList<CustomModuleClientTitleSlice> titles = sw.TitlesAndCrestGlow
            ? active.Data.Titles
                .Take(MaxTitlesCap)
                .Select(t => new CustomModuleClientTitleSlice
                {
                    Id = t.Id,
                    SourceKind = "custom_module",
                    TextEn = CustomModuleTextSanitizer.SanitizeForClientDisplay(t.NameEn),
                    TextVi = CustomModuleTextSanitizer.SanitizeForClientDisplay(t.NameVi),
                    ColorHex = CustomModuleTextSanitizer.NormalizeColorOrDefault(t.ColorHex),
                    ZeroStatChange = true,
                })
                .ToArray()
            : [];

        IReadOnlyList<CustomModuleClientTintSlice> tints = [];
        if (sw.ShaderTints && active.Data.Tints.Count > 0)
        {
            var candidateTints = active.Data.Tints
                .Take(MaxShaderTintsCap)
                .Select(t => new CustomModuleClientTintSlice
                {
                    ItemGroup = t.ItemGroup,
                    ItemNumber = t.ItemNumber,
                    BaseTintHex = CustomModuleTextSanitizer.NormalizeColorOrDefault(t.BaseColorHex, CustomModuleTextSanitizer.DefaultNeutralColorHex),
                    EmissiveHex = CustomModuleTextSanitizer.NormalizeColorOrDefault(t.EmissiveColorHex, CustomModuleTextSanitizer.DefaultEmissiveColorHex),
                    EmissiveStrength = Math.Clamp(t.EmissiveStrength, 0.0, 1.5),
                    StatBonus = 0,
                })
                .ToArray();

            // Drop the entire tint list if its serialized UTF-8 size reaches or exceeds 5,120 bytes.
            if (GetUtf8ByteCount(candidateTints) < 5_120)
            {
                tints = candidateTints;
            }
        }

        IReadOnlyList<CustomModuleClientWeatherSlice> weather = sw.WeatherAndFestivals
            ? active.Data.Weather
                .Take(MaxWeatherEntriesCap)
                .Select(w => new CustomModuleClientWeatherSlice
                {
                    MapNumber = w.MapNumber,
                    Mode = w.Mode,
                    Intensity = Math.Clamp(w.Intensity, 0.0, 1.0),
                    ParticleDensityPercent = Math.Clamp(w.ParticleDensityPercent, 0.0, 100.0),
                    TransitionDurationSeconds = Math.Clamp(w.TransitionDurationSeconds, 0.0, 300.0),
                    LabelEn = string.IsNullOrEmpty(w.FestivalLabelEn) ? null : CustomModuleTextSanitizer.SanitizeForClientDisplay(w.FestivalLabelEn, 64),
                    LabelVi = string.IsNullOrEmpty(w.FestivalLabelVi) ? null : CustomModuleTextSanitizer.SanitizeForClientDisplay(w.FestivalLabelVi, 64),
                })
                .ToArray()
            : [];

        IReadOnlyList<CustomModuleClientRankSlice> ranks = sw.PvmRanksAndTransformRings
            ? active.Data.PvmRanks
                .OrderBy(static r => r.MinPvmPoints)
                .Take(MaxSignedPvmRanks)
                .Select((r, idx) => new CustomModuleClientRankSlice
                {
                    TierIndex = idx + 1,
                    Id = r.Id,
                    NameEn = CustomModuleTextSanitizer.SanitizeForClientDisplay(r.NameEn, 32),
                    NameVi = CustomModuleTextSanitizer.SanitizeForClientDisplay(r.NameVi, 32),
                    MinPvmPoints = r.MinPvmPoints,
                    PvmDamageBonusPercent = Math.Clamp(r.PvmDamageBonusPercent, 0, MaxPvmDamageBonusPercent),
                    PvmDefenseBonusPercent = Math.Clamp(r.PvmDefenseBonusPercent, 0, MaxPvmDefenseBonusPercent),
                    PvmExperienceBonusPercent = Math.Clamp(r.PvmExperienceBonusPercent, 0, MaxPvmExperienceBonusPercent),
                    PvpDamageBonusPercent = 0,
                    PvpDefenseBonusPercent = 0,
                    PvpExperienceBonusPercent = 0,
                })
                .ToArray()
            : [];

        return new CustomModuleClientSlice
        {
            Enabled = true,
            RealmKey = realmKey,
            Revision = active.Revision,
            ExpiresAtUtc = active.ExpiresAtUtc,
            CosmeticStatChangeAlwaysZero = true,
            PvpBonusAlwaysZero = true,
            Titles = titles,
            Tints = tints,
            Weather = weather,
            Ranks = ranks,
        };
    }

    /// <summary>Gets the PvM points for <paramref name="player"/> using <see cref="PvmPointsProvider"/> (0 when unset).</summary>
    /// <param name="player">The player.</param>
    /// <returns>The player's PvM points.</returns>
    public long GetPvmPoints(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return this.PvmPointsProvider?.Invoke(player) ?? 0;
    }

    /// <summary>Finds an active custom invasion wave matching <paramref name="monsterNumber"/> and <paramref name="mapNumber"/> when the custom invasions module is enabled.</summary>
    /// <param name="monsterNumber">The killed monster number.</param>
    /// <param name="mapNumber">The map number.</param>
    /// <param name="wave">Receives the matching wave definition when found.</param>
    /// <returns><c>true</c> if custom invasions are enabled and a wave matches; otherwise <c>false</c>.</returns>
    public bool IsActiveInvasionMonster(short monsterNumber, short mapNumber, out InvasionWaveDefinition? wave)
    {
        var active = this.Current;
        if (!active.EffectiveSwitches.CustomInvasions)
        {
            wave = null;
            return false;
        }

        foreach (var candidate in active.Data.Invasions)
        {
            if (candidate.MonsterNumber == monsterNumber && candidate.MapNumber == mapNumber)
            {
                wave = candidate;
                return true;
            }
        }

        wave = null;
        return false;
    }

    /// <summary>Checks whether an invasion drop rule is allowed under allowlist, currency, level, chance, and Classic purity limits.</summary>
    /// <param name="drop">The drop rule.</param>
    /// <param name="allowlist">Optional explicit allowlist; defaults to <see cref="CustomModuleBundleConfig.AllowedInvasionItems"/>.</param>
    /// <returns><c>true</c> if allowed; otherwise <c>false</c>.</returns>
    public bool IsInvasionDropAllowed(InvasionDropRule drop, IReadOnlySet<(byte Group, short Number)>? allowlist = null)
    {
        ArgumentNullException.ThrowIfNull(drop);
        if (drop.IsCurrency || (drop.ItemGroup == ZenItemGroup && drop.ItemNumber == ZenItemNumber))
        {
            return false;
        }

        if (drop.ItemLevel > 15 || drop.DropChance is <= 0 or > 1.0)
        {
            return false;
        }

        var effectiveAllowlist = allowlist ?? this._config.AllowedInvasionItems;
        if (effectiveAllowlist.Count > 0 && !effectiveAllowlist.Contains((drop.ItemGroup, drop.ItemNumber)))
        {
            return false;
        }

        if (SeasonRegistry.Get(this._realm).IsClassic)
        {
            if (drop.IsPostClassicWing || drop.IsSocketItem || (drop.ItemGroup == 12 && drop.ItemNumber >= 36 && drop.ItemNumber <= 43))
            {
                return false;
            }
        }

        return true;
    }

    private static DateTime ToUtc(DateTime value)
        => value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        };

    private static int GetUtf8ByteCount<T>(T value)
        => JsonSerializer.SerializeToUtf8Bytes(value, JsonOptions).Length;

    private static bool ValidateTitles(
        IReadOnlyList<CustomTitleDefinition> titles,
        int maxCount,
        out string code,
        out string en,
        out string vi)
    {
        if (titles.Count > maxCount)
        {
            code = "titleCount";
            en = $"Title slice exceeds maximum of {maxCount} entries.";
            vi = $"Danh sách danh hiệu vượt quá tối đa {maxCount} mục.";
            return false;
        }

        if (GetUtf8ByteCount(titles) > MaxClientSliceBytes)
        {
            code = "titleSliceSize";
            en = $"Title client slice must be strictly under 5 KB (max {MaxClientSliceBytes} bytes).";
            vi = $"Gói danh hiệu gửi máy khách phải dưới 5 KB (tối đa {MaxClientSliceBytes} byte).";
            return false;
        }

        foreach (var title in titles)
        {
            if (!CustomModuleTextSanitizer.IsValidTitleText(title.NameEn, out en, out vi)
                || !CustomModuleTextSanitizer.IsValidTitleText(title.NameVi, out en, out vi))
            {
                code = "unsafeTitle";
                return false;
            }

            if (!CustomModuleTextSanitizer.IsValidHexRgb(title.ColorHex))
            {
                code = "invalidTitleColor";
                en = $"Title '{title.Id}' has an invalid hex RGB color.";
                vi = $"Danh hiệu '{title.Id}' có mã màu hex RGB không hợp lệ.";
                return false;
            }
        }

        code = string.Empty;
        en = string.Empty;
        vi = string.Empty;
        return true;
    }

    private static bool ValidateTints(
        IReadOnlyList<ShaderTintPreset> tints,
        int maxCount,
        out string code,
        out string en,
        out string vi)
    {
        if (tints.Count > maxCount)
        {
            code = "tintCount";
            en = $"Shader tint slice exceeds maximum of {maxCount} presets.";
            vi = $"Danh sách màu shader vượt quá tối đa {maxCount} cấu hình.";
            return false;
        }

        if (GetUtf8ByteCount(tints) > MaxTintBundleBytes)
        {
            code = "tintSliceSize";
            en = "Serialized shader tint bundle must be strictly under 5,120 bytes.";
            vi = "Gói cấu hình màu shader phải nhỏ hơn 5.120 byte.";
            return false;
        }

        foreach (var tint in tints)
        {
            if (tint.MinUpgradeLevel > 15 || tint.EmissiveStrength is < 0.0 or > 1.5
                || !CustomModuleTextSanitizer.IsValidHexRgb(tint.BaseColorHex)
                || !CustomModuleTextSanitizer.IsValidHexRgb(tint.EmissiveColorHex))
            {
                code = "invalidTint";
                en = $"Shader tint '{tint.Id}' violates upgrade level, emissive strength, or hex RGB bounds.";
                vi = $"Cấu hình màu shader '{tint.Id}' vượt giới hạn cấp độ, độ phát sáng hoặc mã màu hex RGB.";
                return false;
            }
        }

        code = string.Empty;
        en = string.Empty;
        vi = string.Empty;
        return true;
    }

    private static bool ValidateWeather(
        IReadOnlyList<MapWeatherEntry> weather,
        int maxCount,
        bool isClassic,
        out string code,
        out string en,
        out string vi)
    {
        if (weather.Count > maxCount)
        {
            code = "weatherCount";
            en = $"Weather slice exceeds maximum of {maxCount} entries.";
            vi = $"Danh sách thời tiết vượt quá tối đa {maxCount} mục.";
            return false;
        }

        if (GetUtf8ByteCount(weather) > MaxClientSliceBytes)
        {
            code = "weatherSliceSize";
            en = $"Weather client slice must be strictly under 5 KB (max {MaxClientSliceBytes} bytes).";
            vi = $"Gói thời tiết gửi máy khách phải dưới 5 KB (tối đa {MaxClientSliceBytes} byte).";
            return false;
        }

        foreach (var entry in weather)
        {
            if (!Enum.IsDefined(entry.Mode)
                || entry.Intensity is < 0.1 or > 1.0
                || entry.ParticleDensityPercent is < 0 or > 100
                || entry.TransitionDurationSeconds is < 0 or > 300)
            {
                code = "invalidWeather";
                en = $"Weather entry for map {entry.MapNumber} violates mode, intensity, density, or transition bounds.";
                vi = $"Cấu hình thời tiết bản đồ {entry.MapNumber} vượt giới hạn cho phép.";
                return false;
            }

            if (isClassic && entry.MapNumber > ClassicMaxMapNumber)
            {
                code = "classicMapPurity";
                en = $"Classic mode restricts weather maps to 0–{ClassicMaxMapNumber}.";
                vi = $"Chế độ Classic chỉ cho phép bản đồ thời tiết từ 0–{ClassicMaxMapNumber}.";
                return false;
            }
        }

        code = string.Empty;
        en = string.Empty;
        vi = string.Empty;
        return true;
    }

    private static bool ValidateRanksAndRings(
        IReadOnlyList<PvmRankTier> ranks,
        IReadOnlyList<TransformRingDefinition> rings,
        int maxRanksConfig,
        out string code,
        out string en,
        out string vi)
    {
        var maxRanks = Math.Min(MaxSignedPvmRanks, maxRanksConfig);
        if (ranks.Count > maxRanks)
        {
            code = "rankCount";
            en = $"PvM rank slice exceeds maximum of {maxRanks} tiers.";
            vi = $"Danh sách cấp bậc PvM vượt quá tối đa {maxRanks} bậc.";
            return false;
        }

        if (GetUtf8ByteCount(new { ranks, rings }) > MaxClientSliceBytes)
        {
            code = "rankSliceSize";
            en = $"PvM rank/ring client slice must be strictly under 5 KB (max {MaxClientSliceBytes} bytes).";
            vi = $"Gói cấp bậc/nhẫn biến hình gửi máy khách phải dưới 5 KB (tối đa {MaxClientSliceBytes} byte).";
            return false;
        }

        foreach (var rank in ranks)
        {
            if (rank.AllowPvpBonus)
            {
                code = "rankPvpDisallowed";
                en = $"Rank '{rank.Id}' must not enable PvP bonuses.";
                vi = $"Cấp bậc '{rank.Id}' không được bật thưởng PvP.";
                return false;
            }

            if (rank.PvmDamageBonusPercent is < 0 or > MaxPvmDamageBonusPercent
                || rank.PvmDefenseBonusPercent is < 0 or > MaxPvmDefenseBonusPercent
                || rank.PvmExperienceBonusPercent is < 0 or > MaxPvmExperienceBonusPercent)
            {
                code = "rankBounds";
                en = $"Rank '{rank.Id}' exceeds PvM bonus caps (10% damage, 10% defense, 15% experience).";
                vi = $"Cấp bậc '{rank.Id}' vượt giới hạn thưởng PvM (10% sát thương, 10% phòng thủ, 15% kinh nghiệm).";
                return false;
            }
        }

        foreach (var ring in rings)
        {
            if (ring.HasPvpAdvantage)
            {
                code = "ringPvpDisallowed";
                en = $"Transform ring '{ring.Id}' must carry zero PvP advantage.";
                vi = $"Nhẫn biến hình '{ring.Id}' không được mang lợi thế PvP.";
                return false;
            }

            if (ring.DurationSeconds is < 0 or > MaxTransformRingDurationSeconds)
            {
                code = "ringDuration";
                en = $"Transform ring '{ring.Id}' duration must be between 0 and {MaxTransformRingDurationSeconds} seconds.";
                vi = $"Thời lượng nhẫn biến hình '{ring.Id}' phải từ 0 đến {MaxTransformRingDurationSeconds} giây.";
                return false;
            }
        }

        code = string.Empty;
        en = string.Empty;
        vi = string.Empty;
        return true;
    }

    private CustomModuleValidationResult ValidateAndSwap(
        CustomModuleEnvelope envelope,
        IReadOnlySet<short>? classicAllowedMonsters)
    {
        var caps = SeasonRegistry.Get(this._realm);
        var expectedSeasonKey = SeasonRegistry.ToFeatureSeasonKey(this._realm);
        var expectedSeasonCode = caps.Key;

        if (!string.IsNullOrEmpty(this._expectedHostId) && !string.Equals(envelope.HostId, this._expectedHostId, StringComparison.Ordinal))
        {
            return this.Fail("hostMismatch", "Envelope host identifier does not match this host.", "Mã máy chủ trong gói không khớp với máy chủ này.");
        }

        if (!string.Equals(envelope.SeasonKey, expectedSeasonKey, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(envelope.SeasonCode, expectedSeasonCode, StringComparison.OrdinalIgnoreCase))
        {
            return this.Fail("seasonMismatch", "Envelope season key or code does not match this realm.", "Mã phiên bản trong gói không khớp với máy chủ này.");
        }

        if (this._config.EligibleTiers.Count > 0 && !this._config.EligibleTiers.Contains(envelope.Tier))
        {
            return this.Fail("tierNotEligible", $"Tier '{envelope.Tier}' is not eligible for this host.", $"Gói '{envelope.Tier}' không đủ điều kiện cho máy chủ này.");
        }

        if (!string.IsNullOrWhiteSpace(envelope.IntegrityHashSha256))
        {
            var actualHash = ComputeDataHash(envelope.Data);
            if (!CryptographicOperations.FixedTimeEquals(
                Encoding.ASCII.GetBytes(actualHash),
                Encoding.ASCII.GetBytes(envelope.IntegrityHashSha256.Trim().ToLowerInvariant())))
            {
                return this.Fail("integrityMismatch", "Envelope integrity hash does not match payload data.", "Mã băm toàn vẹn của gói không khớp dữ liệu.");
            }
        }

        var nowUtc = ToUtc(this._clock.UtcNow);
        var issuedUtc = ToUtc(envelope.IssuedAtUtc);
        var expiresUtc = ToUtc(envelope.ExpiresAtUtc);
        if (issuedUtc > nowUtc || nowUtc >= expiresUtc)
        {
            return this.Fail("expiredOrNotYetValid", "Envelope is expired or not yet valid.", "Gói mô-đun đã hết hạn hoặc chưa đến thời điểm hiệu lực.");
        }

        if (string.IsNullOrWhiteSpace(envelope.Nonce))
        {
            return this.Fail("missingNonce", "Envelope anti-replay nonce is missing.", "Thiếu mã nonce chống phát lại.");
        }

        var data = envelope.Data ?? CustomModulePackData.Empty;
        if (!ValidateTitles(data.Titles, Math.Min(this._config.MaxTitles, MaxTitlesCap), out var code, out var en, out var vi)
            || !ValidateTints(data.Tints, Math.Min(this._config.MaxTints, MaxShaderTintsCap), out code, out en, out vi)
            || !ValidateWeather(data.Weather, Math.Min(this._config.MaxWeatherEntries, MaxWeatherEntriesCap), caps.IsClassic, out code, out en, out vi)
            || !ValidateRanksAndRings(data.PvmRanks, data.TransformRings, Math.Min(this._config.MaxPvmRanks, MaxConfigPvmRanks), out code, out en, out vi)
            || !this.ValidateInvasions(data.Invasions, caps.IsClassic, classicAllowedMonsters ?? this._config.ClassicAllowedMonsters, out code, out en, out vi))
        {
            return this.Fail(code, en, vi);
        }

        lock (this._reloadGate)
        {
            if (envelope.Revision <= this._highWaterRevision)
            {
                return this.Fail("staleRevision", "Envelope revision is older than or equal to the active high-water mark.", "Phiên bản gói cũ hơn hoặc bằng phiên bản đang hoạt động.");
            }

            if (nowUtc < this._highWaterUtc)
            {
                return this.Fail("clockRollback", "System clock is behind the monotonic high-water timestamp.", "Đồng hồ hệ thống nhỏ hơn mốc thời gian đơn điệu đã ghi nhận.");
            }

            if (this._consumedNonces.Contains(envelope.Nonce))
            {
                return this.Fail("replayNonce", "Envelope nonce has already been consumed.", "Mã nonce của gói đã được sử dụng trước đó.");
            }

            var effectiveSwitches = CustomModuleSwitches.Intersect(
                envelope.ModuleSwitches,
                envelope.PolicySwitches,
                this._config.LocalHostSwitches);

            var nextSnapshot = new CustomModuleSnapshot
            {
                IsLoaded = true,
                Revision = envelope.Revision,
                HostId = envelope.HostId,
                SeasonKey = expectedSeasonKey,
                Tier = envelope.Tier,
                EffectiveSwitches = effectiveSwitches,
                Data = data,
                LoadedAtUtc = nowUtc,
                ExpiresAtUtc = expiresUtc,
            };

            this._consumedNonces.Add(envelope.Nonce);
            this._highWaterRevision = envelope.Revision;
            this._highWaterUtc = nowUtc;
            Volatile.Write(ref this._snapshot, nextSnapshot);

            return new CustomModuleValidationResult
            {
                IsValid = true,
                Snapshot = nextSnapshot,
            };
        }
    }

    private bool ValidateInvasions(
        IReadOnlyList<InvasionWaveDefinition> invasions,
        bool isClassic,
        IReadOnlySet<short>? classicAllowedMonsters,
        out string code,
        out string en,
        out string vi)
    {
        if (GetUtf8ByteCount(invasions) > MaxInvasionSliceBytes)
        {
            code = "invasionSliceSize";
            en = $"Invasion server slice exceeds the {MaxInvasionSliceBytes}-byte limit.";
            vi = $"Gói xâm lược máy chủ vượt quá giới hạn {MaxInvasionSliceBytes} byte.";
            return false;
        }

        var maxConcurrent = Math.Min(this._config.MaxConcurrentInvasionSpawns, MaxConcurrentInvasionSpawnsCap);
        var totalSpawns = 0;

        foreach (var wave in invasions)
        {
            if (wave.Scale is < 1.0 or > 2.0
                || wave.HpMultiplier is < 0.5 or > 20.0
                || wave.DamageMultiplier is < 0.5 or > 10.0
                || wave.SpawnCount is < 1 or > MaxInvasionWaveSpawns
                || wave.RespawnSeconds is < MinInvasionRespawnSeconds or > MaxInvasionRespawnSeconds
                || wave.Radius > MaxInvasionRadius
                || wave.MaxDropsPerKill is < 0 or > MaxDropsPerKill)
            {
                code = "invalidInvasion";
                en = $"Invasion wave '{wave.Id}' violates scale, multiplier, spawn, respawn, radius, or drop count limits.";
                vi = $"Đợt xâm lược '{wave.Id}' vượt giới hạn tỉ lệ, số lượng, thời gian hồi sinh, bán kính hoặc vật phẩm rơi.";
                return false;
            }

            if (!CustomModuleTextSanitizer.IsValidAnnouncement(wave.AnnouncementEn, out en, out vi)
                || !CustomModuleTextSanitizer.IsValidAnnouncement(wave.AnnouncementVi, out en, out vi))
            {
                code = "unsafeAnnouncement";
                return false;
            }

            totalSpawns += wave.SpawnCount;
            if (totalSpawns > maxConcurrent)
            {
                code = "invasionConcurrentCap";
                en = $"Total concurrent invasion spawns exceed the limit of {maxConcurrent}.";
                vi = $"Tổng số quái xâm lược đồng thời vượt quá giới hạn {maxConcurrent}.";
                return false;
            }

            if (isClassic)
            {
                if (wave.MapNumber > ClassicMaxMapNumber)
                {
                    code = "classicMapPurity";
                    en = $"Classic mode restricts invasion maps to 0–{ClassicMaxMapNumber}.";
                    vi = $"Chế độ Classic chỉ cho phép bản đồ xâm lược từ 0–{ClassicMaxMapNumber}.";
                    return false;
                }

                if (classicAllowedMonsters is not null && !classicAllowedMonsters.Contains(wave.MonsterNumber))
                {
                    code = "classicMonsterPurity";
                    en = $"Monster {wave.MonsterNumber} is not allowed in Classic mode.";
                    vi = $"Quái vật {wave.MonsterNumber} không được phép trong chế độ Classic.";
                    return false;
                }
            }

            foreach (var drop in wave.Drops)
            {
                if (!this.IsInvasionDropAllowed(drop))
                {
                    code = drop.IsCurrency || (drop.ItemGroup == ZenItemGroup && drop.ItemNumber == ZenItemNumber)
                        ? "currencyDropDisallowed"
                        : "invalidInvasionDrop";
                    en = code == "currencyDropDisallowed"
                        ? $"Invasion wave '{wave.Id}' cannot grant currency drops."
                        : $"Invasion wave '{wave.Id}' contains a disallowed drop ({drop.ItemGroup}:{drop.ItemNumber}).";
                    vi = code == "currencyDropDisallowed"
                        ? $"Đợt xâm lược '{wave.Id}' không được phép rơi tiền tệ."
                        : $"Đợt xâm lược '{wave.Id}' chứa vật phẩm rơi không được phép ({drop.ItemGroup}:{drop.ItemNumber}).";
                    return false;
                }
            }
        }

        code = string.Empty;
        en = string.Empty;
        vi = string.Empty;
        return true;
    }

    private CustomModuleValidationResult Fail(string code, string reasonEn, string reasonVi)
    {
        var current = this.Current;
        return new CustomModuleValidationResult
        {
            IsValid = false,
            ErrorCode = code,
            ReasonEn = reasonEn,
            ReasonVi = reasonVi,
            Snapshot = current,
            PreservedPrevious = current.IsLoaded,
        };
    }
}
