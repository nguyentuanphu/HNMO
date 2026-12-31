// <copyright file="HubBrainRuntimeCoordinator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.HubBrain;

using System;
using System.Threading;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.LiveReload;
using HNMO.Interfaces.SignedStudio;

/// <summary>
/// Connects <see cref="HubBrainSettingsStore"/> (Row 29) with <see cref="HolidayOptInApplier"/> (Row 28),
/// <see cref="BrandAndFeedVerifiers"/> (Row 27), and <see cref="CustomModulesReloadHook"/> / <see cref="SignedCustomPackVerifier"/> (Row 25).
/// </summary>
public sealed class HubBrainRuntimeCoordinator
{
    private readonly string? _settingsFilePath;
    private readonly string? _holidayStateFilePath;
    private readonly SignedCustomPackVerifier _customPackVerifier = new();
    private readonly Lock _gate = new();
    private SignedPackVerificationResult<ReputationFeedPayload>? _activeReputationFeed;
    private SignedPackVerificationResult<BrandPackPayload>? _activeBrandPack;

    /// <summary>Initializes a new instance of the <see cref="HubBrainRuntimeCoordinator"/> class.</summary>
    /// <param name="settingsFilePath">Path to <c>save/hub-brain-settings.json</c>.</param>
    /// <param name="holidayStateFilePath">Optional path to <c>hnmo-state.json</c> for persisted holiday multipliers.</param>
    public HubBrainRuntimeCoordinator(string? settingsFilePath = null, string? holidayStateFilePath = null)
    {
        this._settingsFilePath = settingsFilePath;
        this._holidayStateFilePath = holidayStateFilePath;
        this.Holidays = new HolidayOptInApplier();
        this.CustomModules = new CustomModulesReloadHook();
    }

    /// <summary>Gets the holiday pack applier (Row 28).</summary>
    public HolidayOptInApplier Holidays { get; }

    /// <summary>Gets the custom modules reload hook (Row 25).</summary>
    public CustomModulesReloadHook CustomModules { get; }

    /// <summary>Gets the most recently verified Brand Studio pack result (Row 27).</summary>
    public SignedPackVerificationResult<BrandPackPayload>? ActiveBrandPack
    {
        get { lock (this._gate) { return this._activeBrandPack; } }
    }

    /// <summary>Applies a signed holiday pack only when <c>HolidayOptIn</c> is enabled in <c>hub-brain-settings.json</c>.</summary>
    public HolidayPackSnapshot ApplyHolidayPack(
        string realmKey,
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!HubBrainSettingsStore.TryLoad(this._settingsFilePath, out var settings) || !settings.HolidayOptIn)
        {
            var off = HolidayPackSnapshot.Vanilla(
                realmKey,
                "Holiday opt-in is off; using defaults.",
                "Tùy chọn sự kiện mùa đang tắt; đang dùng mặc định.");
            this.Holidays.Store.Swap(realmKey, off);
            HolidayRuntimeState.ActivateFromVerifiedSnapshot(off, this._holidayStateFilePath);
            return off;
        }

        context.HostOptIn = settings.HolidayOptIn;
        var result = HolidayOptInApplier.Verify(envelopeUtf8, context);
        if (!result.IsValid || result.Payload is null)
        {
            var fallback = HolidayPackSnapshot.Vanilla(realmKey, result.MessageEn, result.MessageVi);
            this.Holidays.Store.Swap(realmKey, fallback);
            HolidayRuntimeState.ActivateFromVerifiedSnapshot(fallback, this._holidayStateFilePath);
            return fallback;
        }

        var active = new HolidayPackSnapshot
        {
            RealmKey = realmKey,
            IsActive = true,
            Revision = result.Payload.Revision,
            Payload = result.Payload,
            StatusEn = result.MessageEn,
            StatusVi = result.MessageVi,
        };
        this.Holidays.Store.Swap(realmKey, active);
        HolidayRuntimeState.ActivateFromVerifiedSnapshot(active, this._holidayStateFilePath);
        return active;
    }

    /// <summary>Verifies and stores a signed Brand Studio pack (Row 27).</summary>
    public SignedPackVerificationResult<BrandPackPayload> ApplyBrandPack(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = BrandAndFeedVerifiers.VerifyBrandPack(envelopeUtf8, context);
        if (result.IsValid)
        {
            lock (this._gate)
            {
                this._activeBrandPack = result;
            }
        }

        return result;
    }

    /// <summary>Verifies and stores a signed Anti-Cheat Reputation Feed (Row 27).</summary>
    public SignedPackVerificationResult<ReputationFeedPayload> ApplyReputationFeed(
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = BrandAndFeedVerifiers.VerifyReputationFeed(envelopeUtf8, context);
        lock (this._gate)
        {
            this._activeReputationFeed = result.IsValid ? result : null;
        }

        return result;
    }

    /// <summary>Evaluates a fingerprint against the active Reputation Feed using the host's <c>ReputationFeedMode</c>.</summary>
    public ReputationEnforcementAction EvaluateReputation(string? fingerprintHash, DateTimeOffset nowUtc)
    {
        if (!HubBrainSettingsStore.TryLoad(this._settingsFilePath, out var settings))
        {
            return ReputationEnforcementAction.None;
        }

        var mode = settings.ReputationFeedMode switch
        {
            "warn_only" => ReputationEnforcementMode.WarnOnly,
            "auto_block" => ReputationEnforcementMode.AutoBlock,
            _ => ReputationEnforcementMode.Off,
        };

        SignedPackVerificationResult<ReputationFeedPayload>? feed;
        lock (this._gate)
        {
            feed = this._activeReputationFeed;
        }

        return BrandAndFeedVerifiers.EvaluateFingerprint(feed, mode, fingerprintHash, nowUtc);
    }

    /// <summary>Verifies a signed Custom Modules pack and swaps it into <see cref="CustomModules"/> (Row 25).</summary>
    public CustomModulesSnapshot ApplyCustomModulesPack(
        string realmKey,
        ReadOnlySpan<byte> envelopeUtf8,
        SignedPackVerificationContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var result = this._customPackVerifier.Verify(envelopeUtf8, context);
        if (!result.IsValid || result.Payload is null)
        {
            return this.CustomModules.GetActiveOrDefault(realmKey);
        }

        var bundle = SignedCustomPackVerifier.ToBundleOrDefault(result);
        var normalized = CustomModulesValidator.ValidateAndNormalize(bundle, realmKey);
        var snapshot = new CustomModulesSnapshot(
            result.Payload.Revision,
            LiveConfigReloadService.IsClassicTarget(realmKey),
            normalized);
        this.CustomModules.Store.Swap(realmKey, snapshot);
        return snapshot;
    }
}
