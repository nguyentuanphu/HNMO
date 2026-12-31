// <copyright file="CustomModulesValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json;
using HNMO.GameLogic.LiveReload;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Validates and normalizes all 5 lightweight custom module configurations fail-closed,
/// enforcing the &lt; 5 KB shader tint payload limit and Classic 0.97d map/level bounds.
/// </summary>
public static class CustomModulesValidator
{
    private const int MaxTitleLengthLimit = 64;
    private const int MaxActiveTitlesLimit = 16;
    private const int MaxConcurrentSpawnsLimit = 200;
    private const int MinRespawnSeconds = 10;
    private const int MaxRespawnSeconds = 86_400;
    private const int MaxTransitionSeconds = 300;
    private const int MaxRankTierLimit = 50;
    private const int MaxTransformDurationSeconds = 3600;
    private const short MaxClassicMapNumber = 16;

    /// <summary>
    /// Validates <paramref name="bundle"/> and returns a normalized copy for <paramref name="seasonKey"/>.
    /// Throws <see cref="InvalidOperationException"/> on any invalid value so live reload fails closed.
    /// </summary>
    /// <param name="bundle">The candidate custom modules configuration bundle.</param>
    /// <param name="seasonKey">The target season key.</param>
    /// <returns>A validated and normalized <see cref="CustomModulesBundleConfig"/>.</returns>
    public static CustomModulesBundleConfig ValidateAndNormalize(CustomModulesBundleConfig? bundle, string seasonKey)
    {
        if (bundle is null)
        {
            throw new InvalidOperationException("Custom modules configuration bundle cannot be null.");
        }

        var isClassic = LiveConfigReloadService.IsClassicTarget(seasonKey);

        var titles = ValidateTitles(bundle.CustomTitles);
        var shader = ValidateShaderTint(bundle.ShaderTintReskin);
        var invasion = ValidateMonsterInvasion(bundle.CustomMonsterInvasion, isClassic);
        var weather = ValidateMapWeatherFestival(bundle.MapWeatherFestival, isClassic);
        var rankBadge = ValidateRankBadgeAndTransform(bundle.RankBadgeAndTransform);

        return new CustomModulesBundleConfig
        {
            CustomTitles = titles,
            ShaderTintReskin = shader,
            CustomMonsterInvasion = invasion,
            MapWeatherFestival = weather,
            RankBadgeAndTransform = rankBadge,
        };
    }

    /// <summary>
    /// Validates <see cref="ShaderTintReskinConfig"/> and enforces the strict &lt; 5 KB (5120 bytes) payload cap.
    /// </summary>
    /// <param name="config">The shader tint config to validate.</param>
    /// <returns>A validated copy of <paramref name="config"/>.</returns>
    public static ShaderTintReskinConfig ValidateShaderTint(ShaderTintReskinConfig? config)
    {
        if (config is null)
        {
            throw new InvalidOperationException("ShaderTintReskinConfig cannot be null.");
        }

        var payload = config.Payload ?? string.Empty;
        var payloadByteCount = Encoding.UTF8.GetByteCount(payload);
        if (payloadByteCount >= ShaderTintReskinConfig.MaxPayloadBytes)
        {
            throw new InvalidOperationException(
                $"ShaderTintReskinConfig payload size ({payloadByteCount} bytes) must be strictly less than {ShaderTintReskinConfig.MaxPayloadBytes} bytes.");
        }

        var serializedBytes = JsonSerializer.SerializeToUtf8Bytes(config);
        if (serializedBytes.Length >= ShaderTintReskinConfig.MaxPayloadBytes)
        {
            throw new InvalidOperationException(
                $"ShaderTintReskinConfig total serialized size ({serializedBytes.Length} bytes) must be strictly less than {ShaderTintReskinConfig.MaxPayloadBytes} bytes.");
        }

        var tints = config.Tints ?? new List<ShaderTintEntry>();
        foreach (var entry in tints)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.TargetKey) || entry.Intensity < 0f || entry.Intensity > 1f)
            {
                throw new InvalidOperationException("ShaderTintReskinConfig contains an invalid tint entry.");
            }
        }

        return new ShaderTintReskinConfig
        {
            Enabled = config.Enabled,
            HubEnabled = config.HubEnabled,
            HostEnabled = config.HostEnabled,
            Payload = payload,
            Tints = tints.Select(static t => new ShaderTintEntry
            {
                TargetKey = t.TargetKey.Trim(),
                TintHex = string.IsNullOrWhiteSpace(t.TintHex) ? "#FFFFFF" : t.TintHex.Trim(),
                Intensity = t.Intensity,
            }).ToList(),
        };
    }

    private static CustomTitlesConfig ValidateTitles(CustomTitlesConfig? config)
    {
        if (config is null)
        {
            throw new InvalidOperationException("CustomTitlesConfig cannot be null.");
        }

        if (config.MaxTitleLength is < 1 or > MaxTitleLengthLimit)
        {
            throw new InvalidOperationException($"CustomTitlesConfig.MaxTitleLength must be in [1, {MaxTitleLengthLimit}].");
        }

        if (config.MaxActiveTitlesPerPlayer is < 0 or > MaxActiveTitlesLimit)
        {
            throw new InvalidOperationException($"CustomTitlesConfig.MaxActiveTitlesPerPlayer must be in [0, {MaxActiveTitlesLimit}].");
        }

        var entries = config.Titles ?? new List<CustomTitleEntry>();
        foreach (var entry in entries)
        {
            if (entry is null
                || string.IsNullOrWhiteSpace(entry.Id)
                || string.IsNullOrWhiteSpace(entry.DisplayText)
                || entry.DisplayText.Length > config.MaxTitleLength)
            {
                throw new InvalidOperationException("CustomTitlesConfig contains an invalid or oversized title entry.");
            }
        }

        return new CustomTitlesConfig
        {
            Enabled = config.Enabled,
            HubEnabled = config.HubEnabled,
            HostEnabled = config.HostEnabled,
            MaxTitleLength = config.MaxTitleLength,
            MaxActiveTitlesPerPlayer = config.MaxActiveTitlesPerPlayer,
            Titles = entries.Select(static t => new CustomTitleEntry
            {
                Id = t.Id.Trim(),
                DisplayText = t.DisplayText.Trim(),
                ColorHex = string.IsNullOrWhiteSpace(t.ColorHex) ? "#FFFFFF" : t.ColorHex.Trim(),
            }).ToList(),
        };
    }

    private static CustomMonsterInvasionConfig ValidateMonsterInvasion(CustomMonsterInvasionConfig? config, bool isClassic)
    {
        if (config is null)
        {
            throw new InvalidOperationException("CustomMonsterInvasionConfig cannot be null.");
        }

        if (config.MaxConcurrentSpawns is < 0 or > MaxConcurrentSpawnsLimit)
        {
            throw new InvalidOperationException($"CustomMonsterInvasionConfig.MaxConcurrentSpawns must be in [0, {MaxConcurrentSpawnsLimit}].");
        }

        if (config.RespawnIntervalSeconds is < MinRespawnSeconds or > MaxRespawnSeconds)
        {
            throw new InvalidOperationException($"CustomMonsterInvasionConfig.RespawnIntervalSeconds must be in [{MinRespawnSeconds}, {MaxRespawnSeconds}].");
        }

        if (config.MinPlayerLevel < 0 || config.MaxPlayerLevel < config.MinPlayerLevel)
        {
            throw new InvalidOperationException("CustomMonsterInvasionConfig level bounds are invalid.");
        }

        if (config.AllowedMapNumbers is null || config.AllowedMapNumbers.Any(static m => m < 0))
        {
            throw new InvalidOperationException("CustomMonsterInvasionConfig.AllowedMapNumbers cannot be null or contain negative map numbers.");
        }

        var maxLevel = isClassic
            ? Math.Min(config.MaxPlayerLevel, ClassicRules.MaximumLevel)
            : config.MaxPlayerLevel;
        var minLevel = isClassic
            ? Math.Min(config.MinPlayerLevel, maxLevel)
            : config.MinPlayerLevel;
        var maps = isClassic
            ? config.AllowedMapNumbers.Where(static m => m is >= 0 and <= MaxClassicMapNumber).Distinct().ToList()
            : config.AllowedMapNumbers.Distinct().ToList();

        return new CustomMonsterInvasionConfig
        {
            Enabled = config.Enabled,
            HubEnabled = config.HubEnabled,
            HostEnabled = config.HostEnabled,
            MaxConcurrentSpawns = config.MaxConcurrentSpawns,
            RespawnIntervalSeconds = config.RespawnIntervalSeconds,
            MinPlayerLevel = minLevel,
            MaxPlayerLevel = maxLevel,
            AllowedMapNumbers = maps,
        };
    }

    private static MapWeatherFestivalConfig ValidateMapWeatherFestival(MapWeatherFestivalConfig? config, bool isClassic)
    {
        if (config is null)
        {
            throw new InvalidOperationException("MapWeatherFestivalConfig cannot be null.");
        }

        if (config.ParticleDensityPercent is < 0 or > 100)
        {
            throw new InvalidOperationException("MapWeatherFestivalConfig.ParticleDensityPercent must be in [0, 100].");
        }

        if (config.TransitionDurationSeconds is < 0 or > MaxTransitionSeconds)
        {
            throw new InvalidOperationException($"MapWeatherFestivalConfig.TransitionDurationSeconds must be in [0, {MaxTransitionSeconds}].");
        }

        if (config.AllowedMapNumbers is null || config.AllowedMapNumbers.Any(static m => m < 0))
        {
            throw new InvalidOperationException("MapWeatherFestivalConfig.AllowedMapNumbers cannot be null or contain negative map numbers.");
        }

        var maps = isClassic
            ? config.AllowedMapNumbers.Where(static m => m is >= 0 and <= MaxClassicMapNumber).Distinct().ToList()
            : config.AllowedMapNumbers.Distinct().ToList();

        return new MapWeatherFestivalConfig
        {
            Enabled = config.Enabled,
            HubEnabled = config.HubEnabled,
            HostEnabled = config.HostEnabled,
            WeatherType = string.IsNullOrWhiteSpace(config.WeatherType) ? "none" : config.WeatherType.Trim(),
            FestivalId = config.FestivalId?.Trim() ?? string.Empty,
            ParticleDensityPercent = config.ParticleDensityPercent,
            TransitionDurationSeconds = config.TransitionDurationSeconds,
            AllowedMapNumbers = maps,
        };
    }

    private static RankBadgeAndTransformConfig ValidateRankBadgeAndTransform(RankBadgeAndTransformConfig? config)
    {
        if (config is null)
        {
            throw new InvalidOperationException("RankBadgeAndTransformConfig cannot be null.");
        }

        if (config.MaxRankTier is < 0 or > MaxRankTierLimit)
        {
            throw new InvalidOperationException($"RankBadgeAndTransformConfig.MaxRankTier must be in [0, {MaxRankTierLimit}].");
        }

        if (config.TransformDurationSeconds is < 0 or > MaxTransformDurationSeconds)
        {
            throw new InvalidOperationException($"RankBadgeAndTransformConfig.TransformDurationSeconds must be in [0, {MaxTransformDurationSeconds}].");
        }

        if (config.CooldownSeconds < 0)
        {
            throw new InvalidOperationException("RankBadgeAndTransformConfig.CooldownSeconds cannot be negative.");
        }

        if (config.TransformSkinIds is null || config.TransformSkinIds.Any(static id => id < 0))
        {
            throw new InvalidOperationException("RankBadgeAndTransformConfig.TransformSkinIds cannot be null or contain negative IDs.");
        }

        return new RankBadgeAndTransformConfig
        {
            Enabled = config.Enabled,
            HubEnabled = config.HubEnabled,
            HostEnabled = config.HostEnabled,
            MaxRankTier = config.MaxRankTier,
            TransformDurationSeconds = config.TransformDurationSeconds,
            CooldownSeconds = config.CooldownSeconds,
            TransformSkinIds = config.TransformSkinIds.Distinct().ToList(),
        };
    }
}
