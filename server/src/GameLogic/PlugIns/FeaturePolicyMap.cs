// <copyright file="FeaturePolicyMap.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.ObjectModel;
using System.Threading;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerShopCurrencies;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.GameLogic.PlugIns.CatchupCap;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.CustomRanks;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.DuplicateItems;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.ItemRegistration;
using HNMO.GameLogic.PlugIns.ItemStacks;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.Talismans;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WanderingMerchants;
using HNMO.Integrity;
using HNMO.PlugIns;
using HNMO.Security.Core;

/// <summary>
/// Canonical Hub commercial feature groups, sub-feature identifiers, and <see cref="PlugInAttribute"/> GUID mappings
/// used for runtime kill-switch enforcement and plugin activation gating.
/// </summary>
public static class FeaturePolicyMap
{
    /// <summary>
    /// The plug-ins which only bring new coins or new business: they go off at once when their feature is being closed.
    /// All others stay on, so one which is added later never locks away what players have.
    /// </summary>
    private static readonly IReadOnlySet<Guid> OffWhileClosing = new HashSet<Guid>
    {
        typeof(BankTopUpPlugIn).GUID, // the notice of a payment is read from the saved settings, see TopUpController
        typeof(GoblinPointsForPlayTimePlugIn).GUID,
        typeof(PlayerShopCurrenciesFeaturePlugIn).GUID,
        typeof(ShowShopCurrenciesAfterEnterWorldPlugIn).GUID,
        new("ED74E1F8-85EC-42E8-BC03-07CB7221E767"), // ShowShopCurrenciesExtendedPlugIn
    };

    /// <summary>All 7 canonical top-level Hub feature group identifiers.</summary>
    public static IReadOnlyList<string> AllGroupIds => FeatureGateCatalog.AllGroupIds;

    /// <summary>Canonical sub-feature identifiers indexed by top-level Hub group identifier.</summary>
    public static IReadOnlyDictionary<string, IReadOnlyList<string>> SubFeaturesByGroup => FeatureGateCatalog.SubFeaturesByGroup;

    /// <summary>Flattened list of all canonical sub-feature identifiers across all 7 Hub groups.</summary>
    public static IReadOnlyList<string> AllSubFeatureIds => FeatureGateCatalog.AllSubFeatureIds;

    /// <summary>All canonical Hub feature identifiers (7 group IDs plus all 47 sub-feature IDs).</summary>
    public static IReadOnlyList<string> AllCanonicalFeatureIds => FeatureGateCatalog.AllCanonicalFeatureIds;

    /// <summary>Mapping from <see cref="PlugInAttribute"/> plugin GUIDs to canonical Hub feature identifiers.</summary>
    public static IReadOnlyDictionary<Guid, string> PlugInFeatureIds { get; } = BuildPlugInFeatureMap();

    /// <summary>Looks up the canonical Hub feature identifier for an AdminPanel <paramref name="route"/>.</summary>
    /// <param name="route">AdminPanel relative URL or route.</param>
    /// <param name="featureId">The mapped feature or sub-feature identifier when found.</param>
    /// <returns><c>true</c> if gated by a Hub feature; <c>false</c> for core/primary admin routes.</returns>
    public static bool TryGetRouteFeatureId(string? route, out string featureId)
        => FeatureGateCatalog.TryGetFeatureIdForRoute(route, out featureId, out _);

    /// <summary>Looks up the canonical Hub feature identifier for an admin write <paramref name="operation"/>.</summary>
    /// <param name="operation">Audit/executor operation name.</param>
    /// <param name="featureId">The mapped feature identifier when found.</param>
    /// <returns><c>true</c> if mapped to a Hub feature; otherwise <c>false</c>.</returns>
    public static bool TryGetOperationFeatureId(string? operation, out string featureId)
        => FeatureGateCatalog.TryGetFeatureIdForOperation(operation, out featureId);
    /// <summary>Looks up the canonical Hub feature identifier for a plugin <paramref name="plugInId"/>.</summary>
    /// <param name="plugInId">The plugin GUID.</param>
    /// <param name="featureId">The mapped feature or sub-feature identifier when found.</param>
    /// <returns><c>true</c> if mapped to a Hub feature; otherwise <c>false</c>.</returns>
    public static bool TryGetFeatureId(Guid plugInId, out string featureId)
        => PlugInFeatureIds.TryGetValue(plugInId, out featureId!);

    /// <summary>Gets the canonical Hub feature identifier for <paramref name="plugInType"/>, or <c>null</c> if unmapped.</summary>
    /// <param name="plugInType">The plugin <see cref="Type"/>.</param>
    /// <returns>The mapped feature identifier, or <c>null</c>.</returns>
    public static string? GetFeatureId(Type plugInType)
    {
        ArgumentNullException.ThrowIfNull(plugInType);
        return PlugInFeatureIds.TryGetValue(plugInType.GUID, out var featureId) ? featureId : null;
    }

    /// <summary>Returns all plugin GUIDs mapped to <paramref name="featureId"/> (exact or parent group match).</summary>
    /// <param name="featureId">Group or sub-feature identifier (aliases supported).</param>
    /// <returns>Matching plugin GUIDs.</returns>
    public static IReadOnlyList<Guid> GetPlugInIdsForFeature(string? featureId)
    {
        var normalized = FeatureGateCatalog.NormalizeFeatureId(featureId);
        if (normalized is null)
        {
            return [];
        }

        var prefix = normalized + ":";
        return PlugInFeatureIds
            .Where(kv => string.Equals(kv.Value, normalized, StringComparison.Ordinal)
                || kv.Value.StartsWith(prefix, StringComparison.Ordinal))
            .Select(kv => kv.Key)
            .ToList();
    }

    /// <summary>
    /// Determines whether a plug-in stays on while its feature is being closed, see <see cref="IHubFeatureGate.IsFeatureClosing"/>.
    /// The ones which only bring new coins or new business go off at once; the others refuse new business themselves.
    /// </summary>
    /// <param name="plugInId">The plugin GUID.</param>
    /// <returns><c>true</c>, if it stays on.</returns>
    public static bool StaysWhileClosing(Guid plugInId) => !OffWhileClosing.Contains(plugInId);

    /// <summary>Determines whether <paramref name="plugInId"/> is permitted under <paramref name="policyState"/>.</summary>
    /// <param name="plugInId">The plugin GUID.</param>
    /// <param name="policyState">The effective runtime policy state.</param>
    /// <returns><c>true</c> when allowed (or unmapped core plugin); <c>false</c> when mapped feature is disallowed.</returns>
    public static bool IsPlugInAllowed(Guid plugInId, EffectiveFeaturePolicyState policyState)
    {
        ArgumentNullException.ThrowIfNull(policyState);
        return !PlugInFeatureIds.TryGetValue(plugInId, out var featureId) || policyState.IsFeatureAllowed(featureId);
    }

    /// <summary>Determines whether <paramref name="plugInId"/> is permitted under <paramref name="featureGate"/>.</summary>
    /// <param name="plugInId">The plugin GUID.</param>
    /// <param name="featureGate">The unified Hub/host runtime gate.</param>
    /// <returns><c>true</c> when allowed (or unmapped core plugin); <c>false</c> when mapped feature is disallowed.</returns>
    public static bool IsPlugInAllowed(Guid plugInId, IHubFeatureGate featureGate)
    {
        ArgumentNullException.ThrowIfNull(featureGate);
        return featureGate.IsPlugInAllowed(plugInId);
    }

    /// <summary>Creates a runtime policy gate delegate for <see cref="PlugInManager"/> backed by <see cref="DeveloperHub.EvaluateFeaturePolicy"/> or a custom provider.</summary>
    /// <param name="policyProvider">Optional policy evaluator override (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <returns>A delegate checking plugin GUID allowance.</returns>
    public static Func<Guid, bool> CreateRuntimePolicyGate(Func<EffectiveFeaturePolicyState>? policyProvider = null)
    {
        var provider = policyProvider ?? (() => DeveloperHub.EvaluateFeaturePolicy());
        return plugInId => IsPlugInAllowed(plugInId, provider());
    }

    /// <summary>Creates a runtime policy gate delegate for <see cref="PlugInManager"/> backed by <paramref name="featureGate"/>.</summary>
    /// <param name="featureGate">Target unified feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns>A delegate checking plugin GUID allowance.</returns>
    public static Func<Guid, bool> CreateRuntimePolicyGate(IHubFeatureGate featureGate)
    {
        ArgumentNullException.ThrowIfNull(featureGate);
        return plugInId => IsPlugInAllowed(plugInId, featureGate);
    }

    /// <summary>
    /// Attaches Hub runtime policy enforcement to <paramref name="plugInManager"/> and keeps active plugins reconciled
    /// whenever <see cref="DeveloperHub.FeaturePolicyChanged"/> fires until disposed.
    /// </summary>
    /// <param name="plugInManager">Target plugin manager.</param>
    /// <param name="policyProvider">Optional policy evaluator override (defaults to <see cref="DeveloperHub.EvaluateFeaturePolicy"/>).</param>
    /// <returns>An <see cref="IDisposable"/> subscription handle.</returns>
    public static IDisposable BindToDeveloperHub(PlugInManager plugInManager, Func<EffectiveFeaturePolicyState>? policyProvider = null)
    {
        ArgumentNullException.ThrowIfNull(plugInManager);
        if (policyProvider is null)
        {
            return HubFeatureGate.Default.BindPlugInManager(plugInManager);
        }

        plugInManager.SetRuntimePolicyGate(CreateRuntimePolicyGate(policyProvider));
        return new PolicySubscription(plugInManager, null);
    }

    /// <summary>
    /// Attaches unified Hub + host pause runtime policy enforcement to <paramref name="plugInManager"/> and reconciles
    /// active plugins live whenever <see cref="IHubFeatureGate.FeatureAvailabilityChanged"/> fires until disposed.
    /// </summary>
    /// <param name="plugInManager">Target plugin manager.</param>
    /// <param name="featureGate">Unified runtime feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <returns>An <see cref="IDisposable"/> subscription handle.</returns>
    public static IDisposable BindToHubFeatureGate(PlugInManager plugInManager, IHubFeatureGate? featureGate = null)
    {
        ArgumentNullException.ThrowIfNull(plugInManager);
        var gate = featureGate ?? HubFeatureGate.Default;
        plugInManager.SetRuntimePolicyGate(CreateRuntimePolicyGate(gate));
        return new PolicySubscription(plugInManager, gate);
    }

    private static ReadOnlyDictionary<Guid, string> BuildPlugInFeatureMap()
    {
        var map = new Dictionary<Guid, string>
        {
            // payments-vip:*
            [typeof(BankTopUpPlugIn).GUID] = "payments-vip:bank-topups",
            [typeof(TopUpMilestonesPlugIn).GUID] = "payments-vip:topup-milestones",
            [new Guid("41C5E9F0-8A23-41D7-B6E2-1F4089A5C733")] = "payments-vip:topup-milestones", // HnmoTopUpMilestonesCommandHandlerPlugIn
            [new Guid("2A19E6D4-73B8-4E2F-9C41-68B2D3F71204")] = "payments-vip:topup-milestones", // HnmoTopUpMilestonesViewPlugIn
            [typeof(VipPlugIn).GUID] = "payments-vip:vip",
            [new Guid("740F2142-8A90-4B96-881C-C7795B6A9BF4")] = "payments-vip:vip", // HnmoVipRequestHandlerPlugIn
            [new Guid("DD76EF82-1252-4EB2-B0F6-2E9D1DA4EF59")] = "payments-vip:vip", // HnmoVipViewPlugIn
            [typeof(CashShopFeaturePlugIn).GUID] = "payments-vip:cashshop",
            [typeof(CashShopVersionPlugIn).GUID] = "payments-vip:cashshop",
            [typeof(GoblinPointsForPlayTimePlugIn).GUID] = "payments-vip:cashshop",
            [typeof(InventoryExtensionDeliveryPlugIn).GUID] = "payments-vip:cashshop",
            [typeof(VaultExtensionDeliveryPlugIn).GUID] = "payments-vip:cashshop",
            [typeof(SummonerCharacterCardDeliveryPlugIn).GUID] = "payments-vip:cashshop",
            [typeof(RageFighterCharacterCardDeliveryPlugIn).GUID] = "payments-vip:cashshop",
            [typeof(CashShopCoinGrantsAdminOperationPlugIn).GUID] = "payments-vip:cashshop",
            [new Guid("9FDA2830-43CA-46F6-A6E8-BA6FEDF6AF74")] = "payments-vip:cashshop", // CashShopGroupHandlerPlugIn
            [new Guid("89EB6F90-0CB9-4F27-957A-B6D158D01660")] = "payments-vip:cashshop", // CashShopItemBuyRequestHandlerPlugIn
            [new Guid("7C363101-6708-4787-9762-9FECF78D7710")] = "payments-vip:cashshop", // CashShopItemGiftRequestHandlerPlugIn
            [new Guid("A2F0468D-EE44-4EE4-AD47-19A4792F65DB")] = "payments-vip:cashshop", // CashShopOpenStateHandlerPlugIn
            [new Guid("B287730A-7743-43EE-82CD-9EC468BF65F2")] = "payments-vip:cashshop", // CashShopPointInfoRequestHandlerPlugIn
            [new Guid("2D189ACC-EA7D-4816-83CD-9B5C04E45D67")] = "payments-vip:cashshop", // CashShopStorageItemConsumeRequestHandlerPlugIn
            [new Guid("F4068073-8FA2-4F02-B80C-2FFF76B384FA")] = "payments-vip:cashshop", // CashShopStorageListRequestHandlerPlugIn
            [new Guid("6B0D8C52-3E97-4F1A-9C64-D21B7F5A80E3")] = "payments-vip:cashshop", // CashShopPricesShownHandlerPlugIn
            [new Guid("A94F27E1-58CB-4D36-8B7E-13C60E9D2F75")] = "payments-vip:cashshop", // ShowCashShopPricesExtendedPlugIn
            [new Guid("231D55B0-4861-4D22-AAB9-CDC80A106B85")] = "payments-vip:cashshop", // CashShopViewPlugIn
            [typeof(MarketPlugIn).GUID] = "payments-vip:market",
            [typeof(PlayerShopCurrenciesFeaturePlugIn).GUID] = "payments-vip:market",
            [typeof(ShowShopCurrenciesAfterEnterWorldPlugIn).GUID] = "payments-vip:market",
            [new Guid("E16C5D0B-9A43-4F27-98B2-7D31E0C4A5F8")] = "payments-vip:market", // HnmoMarketCommandHandlerPlugIn
            [new Guid("7F2E8D6C-49A1-4B38-8C10-9B64E2D5F1A7")] = "payments-vip:market", // HnmoMarketViewPlugIn
            [new Guid("ED74E1F8-85EC-42E8-BC03-07CB7221E767")] = "payments-vip:market", // ShowShopCurrenciesExtendedPlugIn
            [typeof(EscrowContractsPlugIn).GUID] = "payments-vip:escrow",
            [typeof(ContractChatCommandPlugIn).GUID] = "payments-vip:escrow",
            [new Guid("3C5D7E9F-2A4B-4C6D-8E1F-3B5C7D9E1F2A")] = "payments-vip:escrow", // HnmoEscrowCommandHandlerPlugIn
            [new Guid("2B4C6D8E-1F3A-4B5C-9D0E-2A4B6C8D0E1F")] = "payments-vip:escrow", // HnmoEscrowViewPlugIn
            [typeof(LuckyNumberPlugIn).GUID] = "payments-vip:lucky-number",
            [new Guid("47C9E1B5-6D32-4F8A-A14E-2B9C58F0D4A3")] = "payments-vip:lucky-number", // HnmoLuckyNumberCommandHandlerPlugIn
            [new Guid("1D9E7C42-5A18-4B3D-9E6F-8C40A2B1D5F0")] = "payments-vip:lucky-number", // HnmoLuckyNumberViewPlugIn

            // ultimate-autoplay:*
            [typeof(UltimateAutoPlayPlugIn).GUID] = "ultimate-autoplay:plug-in",
            [new Guid("B8D3C901-4E7A-41F5-8C62-3A9E5B1D7F22")] = "ultimate-autoplay:plug-in", // HnmoUltimateAutoPlayRequestHandlerPlugIn
            [new Guid("E2F49A13-7D8B-4A6C-B3E1-9F4A2C7D6018")] = "ultimate-autoplay:plug-in", // HnmoUltimateAutoPlayViewPlugIn
            [typeof(OfflineLevelingChatCommandPlugIn).GUID] = "ultimate-autoplay:offlevel",

            // studio-content:*
            [typeof(ItemRegistrationFeaturePlugIn).GUID] = "studio-content:item-defs",
            [typeof(MountChainPlugIn).GUID] = "studio-content:mounts",
            [new Guid("5B1D4A82-7E93-46F1-92A0-3C7E8D4B1954")] = "studio-content:mounts", // HnmoMountChainCommandHandlerPlugIn
            [new Guid("6C8E2B41-3F9A-4012-A7C4-5D8E9B2F1042")] = "studio-content:mounts", // HnmoMountChainViewPlugIn
            [typeof(CustomRanksPlugIn).GUID] = "studio-content:custom-ranks",
            [typeof(CustomRankChatCommandPlugIn).GUID] = "studio-content:custom-ranks",
            [new Guid("D6A13C40-8E2B-4B79-9C42-6F1D0E3A8B92")] = "studio-content:custom-ranks", // HnmoCustomRanksCommandHandlerPlugIn
            [new Guid("C4E78B12-3D95-4F62-8A10-5B3E9D2C4F81")] = "studio-content:custom-ranks", // HnmoCustomRanksViewPlugIn
            [typeof(MultiVaultPlugIn).GUID] = "studio-content:vault-chaos",
            [typeof(ChaosRatesPlugIn).GUID] = "studio-content:vault-chaos",
            [typeof(VaultChatCommandPlugIn).GUID] = "studio-content:vault-chaos",
            [new Guid("4A7C2E95-1D3B-4F68-9E0A-5B2C8D7F1E36")] = "studio-content:vault-chaos", // HnmoVaultPageCommandHandlerPlugIn
            [new Guid("8D3F1A62-5B7E-4C09-A2D4-6E91B0C3F7A5")] = "studio-content:vault-chaos", // HnmoVaultPageViewPlugIn
            [typeof(BufferNpcPlugIn).GUID] = "studio-content:npcs",
            [typeof(TeleportNpcPlugIn).GUID] = "studio-content:npcs",
            [typeof(WanderingMerchantsPlugIn).GUID] = "studio-content:npcs",
            [new Guid("E4A7C320-5D91-4B68-8F02-9C4E1A7D2B83")] = "studio-content:npcs", // HnmoTeleportNpcCommandHandlerPlugIn
            [new Guid("B9E4A210-6F38-4C7A-8B15-4D2E9C7A1F60")] = "studio-content:npcs", // HnmoTeleportNpcViewPlugIn
            [typeof(BonusEventsPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(CombatLimitsPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(MapRulesPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(DifficultyPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(RateTuningPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(GuildLimitsPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(FixedItemOptionsPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(TalismanPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(SeasonPlanPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(CatchupCapPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(ItemStackPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(CombiningLeftoversPlugIn).GUID] = "studio-content:rules-balance",
            [new Guid("2F4B8A91-3C12-47D0-95E8-1A7C6D4E2B03")] = "studio-content:rules-balance", // HnmoLeftoversCommandHandlerPlugIn
            [new Guid("9D7A2E14-5B81-4A63-9F02-8C4D1E72A310")] = "studio-content:rules-balance", // HnmoLeftoversViewPlugIn
            [typeof(JewelBankPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(ClearMasterCommandPlugIn).GUID] = "studio-content:rules-balance",
            [new Guid("3C8A9F42-5E1B-47D0-9A63-11D2C87B40E5")] = "studio-content:rules-balance", // HnmoJewelBankCommandHandlerPlugIn
            [new Guid("D7E41F82-6B29-4C1E-A895-3C01E6D2F940")] = "studio-content:rules-balance", // HnmoJewelBankViewPlugIn
            [typeof(MonsterAmountPlugIn).GUID] = "studio-content:rules-balance",
            [typeof(MonsterAttributeScaler).GUID] = "studio-content:rules-balance",
            [new Guid("9A4B2E5C-1D6F-43A8-B7E2-5F0C1A3D9E41")] = "studio-content:rules-balance", // HnmoCatchupCapRequestHandlerPlugIn
            [new Guid("2F3E4A18-7C5D-4B9E-8F12-6D5B4C3E2A10")] = "studio-content:rules-balance", // HnmoCatchupCapViewPlugIn
            [new Guid("E23A5C48-6B7D-491F-B82E-4C109A5D7F32")] = "studio-content:rules-balance", // HnmoSeasonPlanRequestHandlerPlugIn
            [new Guid("7A1E6D32-9C05-41F8-8E4B-5D2A903F14C6")] = "studio-content:rules-balance", // HnmoSeasonPlanViewPlugIn
            [new Guid("9B26E4A1-7C3D-4E58-A0F9-2D6B8C1E5A47")] = "studio-content:rules-balance", // HnmoItemStackCommandHandlerPlugIn
            [new Guid("5E81C2D7-3A94-4B6F-8C05-9D2A7E4B1F63")] = "studio-content:rules-balance", // HnmoItemStackViewPlugIn
            [typeof(ArenaPlugIn).GUID] = "studio-content:arena",
            [typeof(ArenaShopPlugIn).GUID] = "studio-content:arena",
            [typeof(ArenaHeraldPlugIn).GUID] = "studio-content:arena",
            [typeof(ArenaScheduleNoticesPlugIn).GUID] = "studio-content:arena",
            [typeof(ArenaTeamRulesPlugIn).GUID] = "studio-content:arena",
            [typeof(StartGuildWarChatCommandPlugIn).GUID] = "studio-content:arena",
            [typeof(StartRoyaleChatCommandPlugIn).GUID] = "studio-content:arena",
            [new Guid("D4B71E2A-5C96-4F83-9E0B-6A3F8C1D7E25")] = "studio-content:arena", // HnmoArenaTravelRequestHandlerPlugIn
            [new Guid("6A2D9F14-8C3B-4E71-B5A0-1F7E3C9D2B86")] = "studio-content:arena", // HnmoArenaTravelViewPlugIn

            // scale-bots:*
            [typeof(BotFeaturePlugIn).GUID] = "scale-bots:ai-bots",
            [typeof(BotRevengePlugIn).GUID] = "scale-bots:ai-bots",
            [typeof(BotSelfDefensePlugIn).GUID] = "scale-bots:ai-bots",
            [typeof(BotSkillProgressionPlugIn).GUID] = "scale-bots:ai-bots",

            // enterprise-security:*
            [typeof(AntiCheatPlugIn).GUID] = "enterprise-security:anti-cheat",
            [typeof(SpeedHackDetectPlugIn).GUID] = "enterprise-security:anti-cheat",
            [typeof(DuplicateItemsPlugIn).GUID] = "enterprise-security:duplicate-freeze",
            [typeof(ActivityLogPlugIn).GUID] = "enterprise-security:item-trace",
            [typeof(AccountSafetyPlugIn).GUID] = "enterprise-security:account-safety",
            [new Guid("A3E95C72-1F48-4D06-B7C2-94D16E8F0A53")] = "enterprise-security:account-safety", // HnmoAccountSafetyActionHandlerPlugIn
            [new Guid("6D2F8A14-93B7-4E5C-A1D0-58E3C7B92F46")] = "enterprise-security:account-safety", // HnmoAccountSafetyRequestHandlerPlugIn
            [new Guid("F17B4D38-6C2A-49E5-8B93-0D5A2E71C6B4")] = "enterprise-security:account-safety", // HnmoAccountSafetyViewPlugIn
            [typeof(BannedWordsPlugIn).GUID] = "enterprise-security:banned-words",
            [typeof(ChatSpamGuardPlugIn).GUID] = "enterprise-security:banned-words",
            [typeof(MaximumConnectionsPerIpPlugIn).GUID] = "enterprise-security:connection-limits",
            [typeof(LoginTimeoutPlugIn).GUID] = "enterprise-security:connection-limits",

            // whitelabel-classic:*
            [typeof(GameNamePlugIn).GUID] = "whitelabel-classic:whitelabel-client",
        };

        return new ReadOnlyDictionary<Guid, string>(map);
    }

    private sealed class PolicySubscription : IDisposable
    {
        private readonly WeakReference<PlugInManager> _plugInManager;
        private IHubFeatureGate? _featureGate;
        private int _disposed;

        public PolicySubscription(PlugInManager plugInManager, IHubFeatureGate? featureGate)
        {
            this._plugInManager = new WeakReference<PlugInManager>(plugInManager);
            this._featureGate = featureGate;
            if (featureGate is not null)
            {
                featureGate.FeatureAvailabilityChanged += this.OnAvailabilityChanged;
            }
            else
            {
                DeveloperHub.FeaturePolicyChanged += this.OnFeaturePolicyChanged;
            }
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref this._disposed, 1) != 0)
            {
                return;
            }

            if (Interlocked.Exchange(ref this._featureGate, null) is { } gate)
            {
                gate.FeatureAvailabilityChanged -= this.OnAvailabilityChanged;
            }
            else
            {
                DeveloperHub.FeaturePolicyChanged -= this.OnFeaturePolicyChanged;
            }
        }

        private void OnFeaturePolicyChanged(object? sender, EffectiveFeaturePolicyState state)
            => this.ApplyOrDispose();

        private void OnAvailabilityChanged(object? sender, EventArgs e)
            => this.ApplyOrDispose();

        private void ApplyOrDispose()
        {
            if (Volatile.Read(ref this._disposed) != 0)
            {
                return;
            }

            if (this._plugInManager.TryGetTarget(out var manager))
            {
                manager.ApplyRuntimePolicy();
                manager.NotifyObservedConfigurationRefresh(typeof(UltimateAutoPlayPlugIn));
            }
            else
            {
                this.Dispose();
            }
        }
    }
}
