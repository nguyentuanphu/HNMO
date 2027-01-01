// <copyright file="CustomModuleReloadFacade.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

using HNMO.GameLogic.Seasons;
using Microsoft.Extensions.Logging;

/// <summary>
/// Host-only reload facade enforcing caller authorization, full five-module config bounds,
/// fail-closed atomic swapping, and sanitized read-only client slice lookup across all four realms.
/// </summary>
public static class CustomModuleReloadFacade
{
    /// <summary>Maximum title length allowed in host configuration.</summary>
    public const int MaxConfigTitleLength = 64;

    /// <summary>Maximum active titles per player allowed in host configuration.</summary>
    public const int MaxConfigActiveTitlesPerPlayer = 16;

    /// <summary>Maximum concurrent invasion spawns allowed in host configuration.</summary>
    public const int MaxConfigConcurrentSpawns = 200;

    /// <summary>Maximum rank tier count allowed in host configuration.</summary>
    public const int MaxConfigRankTiers = 50;

    /// <summary>Builds a sanitized client slice for the given realm key, failing closed when unknown, missing, inactive, or expired.</summary>
    /// <param name="realmKey">The requested realm key or alias.</param>
    /// <param name="manager">The active bundle manager for that realm, if available.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The sanitized client slice (or empty disabled slice when failing closed).</returns>
    public static CustomModuleClientSlice BuildClientSliceForRealm(
        string? realmKey,
        CustomModuleBundleManager? manager,
        DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(realmKey) || !SeasonRegistry.TryGet(realmKey, out var caps) || caps is null)
        {
            return CustomModuleClientSlice.Disabled(string.Empty);
        }

        if (manager is null)
        {
            return CustomModuleClientSlice.Disabled(SeasonRegistry.ToFeatureSeasonKey(caps.RealmKind));
        }

        return manager.BuildClientSlice(nowUtc);
    }

    /// <summary>Validates bundle configuration bounds across all five modules prior to host reload.</summary>
    /// <param name="config">The candidate host bundle configuration.</param>
    /// <param name="errorCode">Receives machine-readable error code when invalid.</param>
    /// <param name="reasonEn">Receives English failure reason when invalid.</param>
    /// <param name="reasonVi">Receives Vietnamese failure reason when invalid.</param>
    /// <returns><c>true</c> if valid; otherwise <c>false</c>.</returns>
    public static bool ValidateBundleConfig(
        CustomModuleBundleConfig? config,
        out string errorCode,
        out string reasonEn,
        out string reasonVi)
    {
        if (config is null)
        {
            errorCode = "nullConfig";
            reasonEn = "Custom module bundle configuration cannot be null.";
            reasonVi = "Cấu hình gói mô-đun tùy chỉnh không được để trống.";
            return false;
        }

        if (config.MaxTitles is < 0 or > MaxConfigTitleLength)
        {
            errorCode = "configMaxTitles";
            reasonEn = $"Title config limit must be between 0 and {MaxConfigTitleLength}.";
            reasonVi = $"Giới hạn danh hiệu cấu hình phải từ 0 đến {MaxConfigTitleLength}.";
            return false;
        }

        if (config.MaxActiveTitlesPerPlayer is < 0 or > MaxConfigActiveTitlesPerPlayer)
        {
            errorCode = "configMaxActiveTitles";
            reasonEn = $"Max active titles per player must be between 0 and {MaxConfigActiveTitlesPerPlayer}.";
            reasonVi = $"Số danh hiệu kích hoạt tối đa mỗi người chơi phải từ 0 đến {MaxConfigActiveTitlesPerPlayer}.";
            return false;
        }

        if (config.MaxTints is < 0 or > CustomModuleBundleManager.MaxShaderTintsCap)
        {
            errorCode = "configMaxTints";
            reasonEn = $"Shader tint limit must be between 0 and {CustomModuleBundleManager.MaxShaderTintsCap}.";
            reasonVi = $"Giới hạn màu shader phải từ 0 đến {CustomModuleBundleManager.MaxShaderTintsCap}.";
            return false;
        }

        if (config.MaxWeatherEntries is < 0 or > CustomModuleBundleManager.MaxWeatherEntriesCap)
        {
            errorCode = "configMaxWeather";
            reasonEn = $"Weather entry limit must be between 0 and {CustomModuleBundleManager.MaxWeatherEntriesCap}.";
            reasonVi = $"Giới hạn cấu hình thời tiết phải từ 0 đến {CustomModuleBundleManager.MaxWeatherEntriesCap}.";
            return false;
        }

        if (config.MaxPvmRanks is < 0 or > MaxConfigRankTiers)
        {
            errorCode = "configMaxRanks";
            reasonEn = $"Max PvM rank tiers must be between 0 and {MaxConfigRankTiers}.";
            reasonVi = $"Số bậc cấp bậc PvM tối đa phải từ 0 đến {MaxConfigRankTiers}.";
            return false;
        }

        if (config.MaxConcurrentInvasionSpawns is < 0 or > MaxConfigConcurrentSpawns)
        {
            errorCode = "configMaxSpawns";
            reasonEn = $"Max concurrent invasion spawns must be between 0 and {MaxConfigConcurrentSpawns}.";
            reasonVi = $"Số quái xâm lược đồng thời tối đa phải từ 0 đến {MaxConfigConcurrentSpawns}.";
            return false;
        }

        errorCode = string.Empty;
        reasonEn = string.Empty;
        reasonVi = string.Empty;
        return true;
    }

    /// <summary>Executes a host-only reload of signed custom module bundles. Rejects anonymous and player callers while preserving the previous valid snapshot.</summary>
    /// <param name="caller">The caller identity and language context.</param>
    /// <param name="context">The target game context.</param>
    /// <param name="envelopePath">Path to the signed envelope JSON file.</param>
    /// <param name="signaturePath">Path to the detached ECDSA signature file.</param>
    /// <param name="publicKeyPath">Path to the PEM-encoded ECDSA public key file.</param>
    /// <param name="expectedHostId">Expected target host identifier.</param>
    /// <param name="config">Host bundle configuration (validated before swapping).</param>
    /// <param name="classicAllowedMonsters">Optional Classic-mode allowlisted monster numbers.</param>
    /// <param name="logger">Optional logger.</param>
    /// <returns>The reload validation result.</returns>
    public static CustomModuleValidationResult ReloadForHost(
        CustomModuleReloadCaller? caller,
        GameContext context,
        string envelopePath,
        string signaturePath,
        string publicKeyPath,
        string expectedHostId,
        CustomModuleBundleConfig? config = null,
        IReadOnlySet<short>? classicAllowedMonsters = null,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        var current = context.CustomModules.Current;

        if (caller is null || !caller.IsAuthenticated || !caller.IsHost)
        {
            var reasonEn = caller is null || !caller.IsAuthenticated
                ? "Authentication is required to reload custom modules."
                : "Only the host may reload custom modules.";
            var reasonVi = caller is null || !caller.IsAuthenticated
                ? "Cần đăng nhập để tải lại mô-đun tùy chỉnh."
                : "Chỉ máy chủ mới được phép tải lại mô-đun tùy chỉnh.";
            logger?.LogWarning("Unauthorized custom module reload attempt rejected.");
            return new CustomModuleValidationResult
            {
                IsValid = false,
                ErrorCode = "unauthorized",
                ReasonEn = reasonEn,
                ReasonVi = reasonVi,
                Snapshot = current,
                PreservedPrevious = current.IsLoaded,
            };
        }

        if (config is not null && !ValidateBundleConfig(config, out var code, out var en, out var vi))
        {
            logger?.LogWarning("Custom module reload rejected ({Code}): {ReasonEn} | {ReasonVi}", code, en, vi);
            return new CustomModuleValidationResult
            {
                IsValid = false,
                ErrorCode = code,
                ReasonEn = en,
                ReasonVi = vi,
                Snapshot = current,
                PreservedPrevious = current.IsLoaded,
            };
        }

        return CustomModuleHostLoader.TryLoadFromFiles(
            context,
            envelopePath,
            signaturePath,
            publicKeyPath,
            expectedHostId,
            config,
            classicAllowedMonsters,
            logger);
    }
}
