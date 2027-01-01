// <copyright file="IGameContext.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>The running game in which the players are.</summary>
/// <remarks>Missing: the members for features, changes of the configuration and the tables of the experience, until other parts need them.</remarks>
public interface IGameContext
{
    /// <summary>Gets the configuration.</summary>
    GameConfiguration Configuration { get; }

    /// <summary>Gets the access to the stored data.</summary>
    IPersistenceContextProvider PersistenceContextProvider { get; }

    /// <summary>Gets the factory for what worn items give.</summary>
    IItemPowerUpFactory ItemPowerUpFactory { get; }

    /// <summary>Gets the plug-ins.</summary>
    PlugInManager PlugInManager { get; }

    /// <summary>Gets the cached container of feature plug-ins, or <c>null</c> when the context does not provide one.</summary>
    FeaturePlugInContainer? FeaturePlugIns => null;

    /// <summary>Gets the factory of the loggers.</summary>
    ILoggerFactory LoggerFactory { get; }

    /// <summary>Gets the clock.</summary>
    IClock Clock { get; }

    /// <summary>Gets the realm, whose rules can differ.</summary>
    RealmKind Realm { get; }

    /// <summary>Gets what adds experience and raises levels.</summary>
    ExperienceAward Leveling { get; }

    /// <summary>Gets the experience rates of the server.</summary>
    ServerExperienceRates ExperienceRates { get; }

    /// <summary>Gets the rules for the points of an outlaw.</summary>
    IOutlawRules OutlawRules { get; }

    /// <summary>Gets what monsters can drop. After a change of the configuration it's another one.</summary>
    DropCatalog DropCatalog { get; }

    /// <summary>Gets the multipliers of drops.</summary>
    IDropRateSource DropRates { get; }

    /// <summary>Gets the rule for the money of a kill.</summary>
    IKillMoney KillMoney { get; }

    /// <summary>Gets what splits money among players.</summary>
    IMoneyDistribution MoneyDistribution { get; }

    /// <summary>Gets what knows the items which a quest needs.</summary>
    IQuestItemMatcher QuestItemMatcher { get; }

    /// <summary>Gets who may defend against whom.</summary>
    SelfDefenseRegister<Player> SelfDefense { get; }

    /// <summary>Gets the parties.</summary>
    IPartyManager PartyManager { get; }

    /// <summary>Gets the rooms for duels.</summary>
    DuelRoomManager DuelRoomManager { get; }

    /// <summary>Gets what saves a trade.</summary>
    ITradeSaver TradeSaver { get; }

    /// <summary>Gets what the realm, the account and the origin of items forbid.</summary>
    IPlayerRestrictions Restrictions { get; }

    /// <summary>Gets the values of the kinds of items.</summary>
    IItemStatSettings ItemStatSettings { get; }

    /// <summary>Gets the prices of items.</summary>
    ItemPrices ItemPrices { get; }

    /// <summary>Gets what adds taxes to prices.</summary>
    ICastleSiegeTaxProvider CastleSiegeTaxes { get; }

    /// <summary>Gets what knows how the host has changed the chances of jewels.</summary>
    IRateTuning RateTuning { get; }

    /// <summary>Gets what the realm says about characters.</summary>
    ICharacterRules CharacterRules { get; }

    /// <summary>Gets the rules for warps.</summary>
    IWarpRules WarpRules { get; }

    /// <summary>Gets the rules for logins.</summary>
    ILoginRules LoginRules { get; }

    /// <summary>Gets what knows the bosses of HNMO itself.</summary>
    IBossRules BossRules => GameLogic.BossRules.Instance;

    /// <summary>Gets the optional opt-in world boss contribution tracker (null when disabled).</summary>
    IBossContributionTracker? BossContributionTracker => null;

    /// <summary>Gets the optional opt-in per-skill cooldown guard (null when disabled).</summary>
    ISkillCooldownGuard? SkillCooldownGuard => null;

    /// <summary>Gets the optional non-blocking activity log service (null when unavailable).</summary>
    ActivityLog.ActivityLogService? ActivityLog => null;

    /// <summary>Gets the optional opt-in capability lease verifier (null when disabled / passthrough).</summary>
    ICapabilityLeaseVerifier? CapabilityLeaseVerifier => null;

    /// <summary>Gets the optional signed custom cosmetic and PvM module bundle manager, or <c>null</c> when the context does not provide one.</summary>
    CustomModules.CustomModuleBundleManager? CustomModules => null;

    /// <summary>Gets the resets of HNMO itself.</summary>
    IResetRules ResetRules => GameLogic.ResetRules.Instance;

    /// <summary>Gets the rules for clearing master skills.</summary>
    IClearMasterRules ClearMasterRules => GameLogic.ClearMasterRules.Instance;

    /// <summary>Gets the rules for Season 9 / Arena event commands and Battle Trophy exchanges.</summary>
    IHnmoEventRules EventRules => HnmoEventRules.Instance;

    /// <summary>Gets the characters which go on without their players.</summary>
    OfflinePlayerManager OfflinePlayerManager { get; }

    /// <summary>Gets what counts the licensed players.</summary>
    ILicensedPlaces LicensedPlaces => GameLogic.LicensedPlaces.Instance;

    /// <summary>Gets what knows which features the hub allows; <c>null</c> if there is no hub.</summary>
    IHubFeatureGate? HubFeatureGate => null;

    /// <summary>Gets what is set up for Discord.</summary>
    IDiscordSettings DiscordSettings => GameLogic.DiscordSettings.Instance;

    /// <summary>Gets what knows the blocked accounts.</summary>
    IAccountBlocks AccountBlocks => GameLogic.AccountBlocks.Instance;

    /// <summary>Gets what keeps the coins of the realms together.</summary>
    ISharedCoins SharedCoins { get; }

    /// <summary>Gets the rules for attacks and skills.</summary>
    ISkillRules SkillRules { get; }

    /// <summary>Gets the rules for guilds.</summary>
    IGuildRules GuildRules { get; }

    /// <summary>Gets what other parts of the game say about quests.</summary>
    IQuestRules QuestRules { get; }

    /// <summary>Gets the rules of HNMO for mini games.</summary>
    IMiniGameRules MiniGameRules { get; }

    /// <summary>Gets what knows the running mini games.</summary>
    IMiniGameManager MiniGames { get; }

    /// <summary>Gets the rules of HNMO about chatting.</summary>
    IChatRules ChatRules { get; }

    /// <summary>Gets the audit sink invoked when time-limited items expire.</summary>
    IItemExpiryAuditSink ItemExpiryAuditSink => NullItemExpiryAuditSink.Instance;

    /// <summary>Gets what other parts of the game say about duels.</summary>
    IDuelRules DuelRules { get; }

    /// <summary>Gets all players of this moment, also those who are just leaving.</summary>
    /// <returns>The players.</returns>
    ValueTask<IReadOnlyList<Player>> GetPlayersAsync();

    /// <summary>Gets a map. It's made when it's needed for the first time.</summary>
    /// <param name="definition">The definition of the map.</param>
    /// <returns>The map; <c>null</c> if this server doesn't have it.</returns>
    ValueTask<GameMap?> GetMapAsync(GameMapDefinition definition);

    /// <summary>Gets a map only to choose a place on it. That's also possible while the game ends and all players are stored.</summary>
    /// <param name="definition">The stored map.</param>
    /// <returns>The map; <c>null</c> if it isn't available.</returns>
    ValueTask<GameMap?> GetMapForPlaceAsync(GameMapDefinition definition);
}
