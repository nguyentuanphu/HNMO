// <copyright file="BotConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// The admin-panel editable configuration of the <see cref="BotFeaturePlugIn"/>.
/// </summary>
public class BotConfiguration
{
    /// <summary>
    /// The hard limit of characters a single account can hold in the game.
    /// </summary>
    public const int MaxCharactersPerAccountLimit = 5;

    /// <summary>
    /// Gets or sets a value indicating whether the bot feature is enabled.
    /// Disabled by default so that enabling bots is always an explicit, deliberate action.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_Enabled_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_Enabled_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all bot accounts and characters should be deleted.
    /// When set, the feature purges every bot account on the next startup before generating fresh
    /// ones, and then automatically clears this flag again. Use it to reset the bot population.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ResetBots_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ResetBots_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool ResetBots { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether all bot accounts and characters should be deleted
    /// WITHOUT being regenerated. Unlike <see cref="ResetBots"/> this also turns <see cref="Enabled"/>
    /// off - otherwise the very same pass would generate the population again - so it is the single
    /// switch for "I do not want bots on this server anymore". Clears itself afterwards.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PurgeBots_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PurgeBots_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool PurgeBots { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether newly generated bot characters start as fresh
    /// characters, the way a player who just created one does: at level 1 with level-0 starter
    /// equipment, no reset history and only the skills its level-1 stats allow. This only affects
    /// characters which are generated from now on - an existing bot population keeps its state
    /// until it is regenerated (<see cref="ResetBots"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_StartAsFreshCharacters_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_StartAsFreshCharacters_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool StartAsFreshCharacters { get; set; }

    /// <summary>
    /// Gets or sets the minimum starting level for newly created bots, or <c>null</c> to use the default startup profile.
    /// Existing bots are not changed.
    /// </summary>
    [Range(1, 10000)]
    public int? MinLevel { get; set; }

    /// <summary>
    /// Gets or sets the maximum starting level for newly created bots, or <c>null</c> to use the default startup profile.
    /// Existing bots are not changed.
    /// </summary>
    [Range(1, 10000)]
    public int? MaxLevel { get; set; }

    /// <summary>
    /// Gets or sets the minimum starting reset count for newly created bots, or <c>null</c> to use the default startup profile.
    /// Existing bots are not changed.
    /// </summary>
    [Range(0, 100000)]
    public int? MinResets { get; set; }

    /// <summary>
    /// Gets or sets the maximum starting reset count for newly created bots, or <c>null</c> to use the default startup profile.
    /// Existing bots are not changed.
    /// </summary>
    [Range(0, 100000)]
    public int? MaxResets { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the bot population rotates its presence over the day:
    /// fewer bots are online at night, most in the evening, with bots smoothly logging in and out -
    /// like a real player base, instead of the same characters being online 24/7.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PresenceRotation_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PresenceRotation_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool PresenceRotation { get; set; } = true;

    /// <summary>
    /// Gets or sets the share (in percent) of bots which stays online at the quietest time of day.
    /// 100 effectively disables the rotation effect.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MinOnlineSharePercent_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MinOnlineSharePercent_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public int MinOnlineSharePercent { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether one bot leaves for every real player on its game server, down to
    /// <see cref="MinOnlineSharePercent"/>. It's a part of <see cref="PresenceRotation"/>.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MakeRoomForPlayers_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MakeRoomForPlayers_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool MakeRoomForPlayers { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the number of bots follows <see cref="CrowdPattern"/> and the peak hours of
    /// the host (see <see cref="BotCrowdPolicy"/>), instead of the curve of <see cref="PresenceRotation"/>. Disabled by default.
    /// </summary>
    public bool CrowdPatternEnabled { get; set; }

    /// <summary>
    /// Gets or sets the pattern which tells how many of the bots stay online outside of the peak hours.
    /// </summary>
    public HNMO.Interfaces.BotPopulationPresetId CrowdPattern { get; set; } = HNMO.Interfaces.BotPopulationPresetId.LivelyTownFarm;

    /// <summary>
    /// Gets or sets the hour (0..23, in the time zone of the host) at which the peak hours start.
    /// </summary>
    [Range(0, 23)]
    public int CrowdPeakStartHour { get; set; } = 18;

    /// <summary>
    /// Gets or sets the hour (0..23, in the time zone of the host) at which the peak hours end. When it's the same as
    /// <see cref="CrowdPeakStartHour"/>, the whole day is peak time.
    /// </summary>
    [Range(0, 23)]
    public int CrowdPeakEndHour { get; set; } = 23;

    /// <summary>
    /// Gets or sets the number of bot accounts. Together with <see cref="MaxCharactersPerAccount"/>
    /// this defines the generated bot population, e.g. 10 accounts × 5 characters = 50 bot characters.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_NumberOfAccounts_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_NumberOfAccounts_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [Range(0, 1000)]
    public int NumberOfAccounts { get; set; } = 10;

    /// <summary>
    /// Gets or sets the number of characters per bot account. An account can hold at most
    /// <see cref="MaxCharactersPerAccountLimit"/> (5) characters, so this value is clamped on use.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MaxCharactersPerAccount_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MaxCharactersPerAccount_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [Range(1, MaxCharactersPerAccountLimit)]
    public int MaxCharactersPerAccount { get; set; } = MaxCharactersPerAccountLimit;

    /// <summary>
    /// Gets or sets the share (in percent) of a game server's maximum player count which its bots may
    /// occupy. Bots count towards that limit like players do, and a full server turns new clients away -
    /// so the rest of the capacity stays reserved for real players, who must never be denied a slot by a
    /// bot. The population is split over all configured game servers accordingly (see
    /// <see cref="BotServerPartition"/>); accounts which do not fit stay offline until the servers offer
    /// the room for them.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BotCapacityPercent_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BotCapacityPercent_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [Range(1, 100)]
    public int BotCapacityPercent { get; set; } = 60;

    /// <summary>
    /// Gets or sets a value indicating whether bots pay the configured reset costs (zen, reset items)
    /// when they reset their character on a server with the reset feature enabled. Off by default:
    /// bots don't take part in the player economy the costs are balanced for, so charging them only
    /// stalls their progression (a bot can't farm zen for a billion-zen reset the way players trade).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BotsPayResetCosts_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BotsPayResetCosts_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool BotsPayResetCosts { get; set; }

    /// <summary>
    /// Gets or sets how many Jewels of Bless, Soul, Life and Chaos a bot keeps of each kind. Bots only pick up
    /// the jewels they can actually spend on their own gear (see <c>BotJewelHandler</c>) and stop
    /// collecting a kind once they hold this many; whatever they carry above it is sold on the next
    /// merchant visit. The sensible value depends entirely on the server's drop rates - on a high rate
    /// server a bot refills a big stock within hours, so a low limit keeps its backpack usable.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_JewelStockPerKind_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_JewelStockPerKind_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [Range(0, 100)]
    public int JewelStockPerKind { get; set; } = 10;

    /// <summary>
    /// Gets or sets the number of potion charges (per healing and per mana potions) a bot stocks up to
    /// at a merchant. Merchants sell potions in stacks of different sizes, so this is the target the bot
    /// buys towards, not a stack count.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PotionStockCharges_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PotionStockCharges_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    [Range(10, 255)]
    public int PotionStockCharges { get; set; } = 60;

    /// <summary>
    /// Gets or sets the maps bots never warp to: they don't pick them as hunting grounds, don't follow
    /// a party leader there, don't enter events held on them, and a bot which logs in on one leaves it.
    /// Players are not affected. Empty by default; servers use it for maps where a bot does more harm
    /// than good, like the Arena (players' duels and cage tricks) or Crywolf.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MapsForbiddenForBots_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MapsForbiddenForBots_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public ICollection<GameMapDefinition> MapsForbiddenForBots { get; set; } = new List<GameMapDefinition>();

    /// <summary>
    /// Gets or sets a comma separated list of login names of existing accounts to animate as bots.
    /// This is an optional extra hook alongside the generated population (see
    /// <see cref="NumberOfAccounts"/>): every listed account gets a bot driving its first character.
    /// These accounts are animated as-is and are not part of the partitioned, capacity-limited
    /// population, so leave it empty unless you specifically want to drive existing accounts.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ProofOfConceptAccounts_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ProofOfConceptAccounts_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public string ProofOfConceptAccounts { get; set; } = string.Empty;

    /// <summary>
    /// Gets or sets a value indicating whether bots skip world bosses and golden monsters and yield spots when human players hunt nearby.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ForbidBossAndGoldenTargets_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ForbidBossAndGoldenTargets_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool ForbidBossAndGoldenTargets { get; set; } = true;

    /// <summary>
    /// Gets or sets the maximum item upgrade level a bot can wear or upgrade its gear to (<c>0..15</c>).
    /// </summary>
    [Range(0, 15)]
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MaxWearItemLevel_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MaxWearItemLevel_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public int MaxWearItemLevel { get; set; } = 15;

    /// <summary>
    /// Gets or sets a value indicating whether bots are allowed to equip excellent gear.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AllowExcellentGear_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AllowExcellentGear_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool AllowExcellentGear { get; set; } = true;

    /// <summary>
    /// Gets or sets the gear tier which bots follow (see <see cref="BotGearTierHandler"/>). It never goes above
    /// <see cref="MaxWearItemLevel"/>, and excellent gear needs <see cref="AllowExcellentGear"/> as well.
    /// </summary>
    public HNMO.Interfaces.BotGearTierPresetId GearTier { get; set; } = HNMO.Interfaces.BotGearTierPresetId.Natural;

    /// <summary>
    /// Gets or sets a value indicating whether bots are allowed to equip ancient gear.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AllowAncientGear_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AllowAncientGear_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool AllowAncientGear { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether bots automatically equip free milestone wings at levels 180, 280, and 400.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AutoEquipMilestoneWings_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AutoEquipMilestoneWings_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool AutoEquipMilestoneWings { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether bots may enter Blood Castle or Devil Square
    /// on the event timetable. Disabled by default.
    /// </summary>
    public bool EventTimetableEnabled { get; set; }

    /// <summary>
    /// Gets or sets how many slots inside an event are strictly reserved for real players (<c>1..20</c>).
    /// </summary>
    [Range(1, 20)]
    public int ReservedEventSlotsForRealPlayers { get; set; } = 2;

    /// <summary>
    /// Gets or sets the population preset used when evaluating <see cref="EventTimetableEnabled"/>.
    /// </summary>
    public HNMO.Interfaces.BotPopulationPresetId EventTimetablePreset { get; set; } = HNMO.Interfaces.BotPopulationPresetId.LivelyTownFarm;

    /// <summary>
    /// Gets or sets a value indicating whether bots are counted in public server load indicators and connection counts.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_IncludeBotsInLoadIndicators_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_IncludeBotsInLoadIndicators_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool IncludeBotsInLoadIndicators { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether bot characters appear on public level, reset, class, and online ranking boards.
    /// Off by default. Bots always stay excluded from reward rankings, Top Races, Hall of Fame, guild, gens, duel, PK, and mini-game boards.
    /// Players are never shown any label or hint that a ranked character is a bot.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ShowBotsOnRankings_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ShowBotsOnRankings_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool ShowBotsOnRankings { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether bots answer private messages and requests for a trade, a duel or a
    /// friendship with a short private message (see <see cref="BotReplies"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AnswerPlayers_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_AnswerPlayers_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool AnswerPlayers { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether a player gets more answers from the same bot in a row
    /// (see <see cref="BotReplies.MaximumAnswersOfLongConversations"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_LongConversations_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_LongConversations_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool LongConversations { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether bots occasionally post ambient persona chat in safe zones and markets
    /// (see <see cref="OfflineSmartBotChatEngine"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_SmartAmbientChat_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_SmartAmbientChat_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool SmartAmbientChat { get; set; } = false;

    /// <summary>
    /// Gets or sets a value indicating whether a bot in the party of a player fights the same monster as the player and
    /// waits for the player after a death (see <see cref="BotTeamPlay"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_TeamPlay_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_TeamPlay_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool TeamPlay { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether bots step back when they are nearly dead, and avoid places and maps where
    /// monsters killed them repeatedly (see <see cref="BotCaution"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_CarefulFighting_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_CarefulFighting_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool CarefulFighting { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether each bot has its own usual hours to play and leans to training, fighting or
    /// talking (see <see cref="BotNature"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_OwnNature_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_OwnNature_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool OwnNature { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether bots sell simple gear which they found in a personal store (see <see cref="BotStore"/>).
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PersonalStores_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_PersonalStores_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool PersonalStores { get; set; } = true;

    /// <summary>
    /// Gets or sets the number of items which an account can buy from bots in a day.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MaximumPurchasesPerDay_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_MaximumPurchasesPerDay_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public int MaximumPurchasesPerDay { get; set; } = 5;

    /// <summary>Gets or sets the minimum host price in Zen for a Jewel of Bless sold by a bot.</summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BlessStorePrice_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BlessStorePrice_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public long BlessStorePrice { get; set; } = 9_000_000;

    /// <summary>Gets or sets the minimum host price in Zen for a Jewel of Soul sold by a bot.</summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_SoulStorePrice_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_SoulStorePrice_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public long SoulStorePrice { get; set; } = 6_000_000;

    /// <summary>Gets or sets the minimum host price in Zen for a Jewel of Chaos sold by a bot.</summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ChaosStorePrice_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_ChaosStorePrice_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public long ChaosStorePrice { get; set; } = 1_000_000;

    /// <summary>
    /// Gets or sets a value indicating whether bots found small guilds of their own and join them
    /// (see <see cref="BotGuildHandler"/>). Guilds which exist already stay when it's switched off.
    /// </summary>
    [Display(Name = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BotGuilds_Name), Description = nameof(HNMO.GameLogic.Properties.PlugInResources.BotConfiguration_BotGuilds_Description), ResourceType = typeof(HNMO.GameLogic.Properties.PlugInResources))]
    public bool BotGuilds { get; set; } = true;

    /// <summary>
    /// Returns the effective maximum item upgrade level allowed for bots, clamped to <c>0..15</c>.
    /// </summary>
    /// <returns>The clamped maximum item upgrade level.</returns>
    public int GetEffectiveMaxWearItemLevel() => Math.Clamp(this.MaxWearItemLevel, 0, 15);

    /// <summary>
    /// Gets what bots may wear: the chosen <see cref="GearTier"/>, limited by the other settings of the host.
    /// </summary>
    /// <returns>The limits.</returns>
    /// <remarks>Deliberately a method, like <see cref="GetEffectiveCharactersPerAccount"/>.</remarks>
    public HNMO.Interfaces.BotGearCeilingResult GetGearCeiling()
    {
        var ceiling = HNMO.Interfaces.BotGearTierPresets.Evaluate(this.GearTier, this.MaxWearItemLevel);
        return ceiling with { EffectiveExcellentAllowed = ceiling.EffectiveExcellentAllowed && this.AllowExcellentGear };
    }

    /// <summary>
    /// Gets a value indicating whether any custom level or reset range is configured for newly created bots.
    /// </summary>
    /// <returns><c>true</c> if at least one of <see cref="MinLevel"/>, <see cref="MaxLevel"/>, <see cref="MinResets"/>, or <see cref="MaxResets"/> is set.</returns>
    /// <remarks>Deliberately a method: a get-only property would end up in the serialized plugin configuration JSON.</remarks>
    public bool HasCustomStartRange()
        => this.MinLevel is not null
           || this.MaxLevel is not null
           || this.MinResets is not null
           || this.MaxResets is not null;

    /// <summary>
    /// Resolves the effective starting level range for newly created bots, clamped to <c>[1..maxSeasonLevel]</c>.
    /// Returns <c>null</c> when neither <see cref="MinLevel"/> nor <see cref="MaxLevel"/> is configured.
    /// When both are set and <see cref="MinLevel"/> exceeds <see cref="MaxLevel"/>, the bounds are swapped.
    /// </summary>
    /// <param name="maxSeasonLevel">The season's maximum character level.</param>
    /// <param name="defaultMin">The fallback minimum level when only <see cref="MaxLevel"/> is set.</param>
    /// <param name="defaultMax">The fallback maximum level when only <see cref="MinLevel"/> is set.</param>
    /// <returns>The clamped <c>(Min, Max)</c> level range, or <c>null</c> if no custom range is configured.</returns>
    /// <remarks>Deliberately a method: a get-only property would end up in the serialized plugin configuration JSON.</remarks>
    public (int Min, int Max)? GetEffectiveLevelRange(int maxSeasonLevel, int defaultMin = 1, int defaultMax = 1)
    {
        if (this.MinLevel is null && this.MaxLevel is null)
        {
            return null;
        }

        var ceiling = Math.Max(1, maxSeasonLevel);
        var min = this.MinLevel is { } configuredMin
            ? Math.Clamp(configuredMin, 1, ceiling)
            : (int?)null;
        var max = this.MaxLevel is { } configuredMax
            ? Math.Clamp(configuredMax, 1, ceiling)
            : (int?)null;

        if (min is { } minValue && max is { } maxValue)
        {
            return minValue <= maxValue ? (minValue, maxValue) : (maxValue, minValue);
        }

        if (min is { } onlyMin)
        {
            var effectiveMax = Math.Clamp(Math.Max(defaultMax, onlyMin), 1, ceiling);
            return (onlyMin, effectiveMax);
        }

        var onlyMax = max!.Value;
        var effectiveMin = Math.Clamp(Math.Min(defaultMin, onlyMax), 1, onlyMax);
        return (effectiveMin, onlyMax);
    }

    /// <summary>
    /// Resolves the effective starting reset range for newly created bots, clamped to <c>[0..maxSeasonResets]</c>.
    /// Returns <c>null</c> when neither <see cref="MinResets"/> nor <see cref="MaxResets"/> is configured.
    /// When both are set and <see cref="MinResets"/> exceeds <see cref="MaxResets"/>, the bounds are swapped.
    /// </summary>
    /// <param name="maxSeasonResets">The season's maximum reset count (0 when resets are disabled or unlimited).</param>
    /// <returns>The clamped <c>(Min, Max)</c> reset range, or <c>null</c> if no custom range is configured.</returns>
    /// <remarks>Deliberately a method: a get-only property would end up in the serialized plugin configuration JSON.</remarks>
    public (int Min, int Max)? GetEffectiveResetRange(int maxSeasonResets)
        => this.GetEffectiveResetRange(maxSeasonResets > 0 ? maxSeasonResets : null, resetsEnabled: maxSeasonResets > 0);

    /// <summary>
    /// Computes the effective starting reset range for newly created bots.
    /// When resets are disabled, returns <c>(0, 0)</c>. When resets are enabled without a limit
    /// (<paramref name="maxSeasonResets"/> is <c>null</c> or non-positive), uses the host's configured
    /// bounds directly (if only <see cref="MinResets"/> is set, uses that exact value).
    /// Returns <c>null</c> when both <see cref="MinResets"/> and <see cref="MaxResets"/> are unset.
    /// </summary>
    /// <param name="maxSeasonResets">The season's positive reset limit, or <c>null</c> when unlimited.</param>
    /// <param name="resetsEnabled">Whether the reset feature is enabled on this season.</param>
    /// <returns>The resolved reset range, or <c>null</c> to use default profile behavior.</returns>
    public (int Min, int Max)? GetEffectiveResetRange(int? maxSeasonResets, bool resetsEnabled)
    {
        if (this.MinResets is null && this.MaxResets is null)
        {
            return null;
        }

        if (!resetsEnabled)
        {
            return (0, 0);
        }

        if (maxSeasonResets is { } limit && limit > 0)
        {
            var min = Math.Clamp(this.MinResets ?? 0, 0, limit);
            var max = Math.Clamp(this.MaxResets ?? limit, 0, limit);
            if (min > max)
            {
                (min, max) = (max, min);
            }

            return (min, max);
        }

        // Resets enabled without a limit: honor the host's own numbers.
        var minUnbounded = Math.Max(0, this.MinResets ?? 0);
        var maxUnbounded = this.MaxResets is { } rawMax ? Math.Max(0, rawMax) : minUnbounded;
        if (minUnbounded > maxUnbounded)
        {
            (minUnbounded, maxUnbounded) = (maxUnbounded, minUnbounded);
        }

        return (minUnbounded, maxUnbounded);
    }

    /// <summary>
    /// Clamps a requested characters-per-account count to <c>[1..MaxCharactersPerAccountLimit]</c> and,
    /// when a positive <see cref="DataModel.Configuration.GameConfiguration.MaximumCharactersPerAccount"/>
    /// is supplied, never above that game configuration limit.
    /// </summary>
    /// <param name="requested">The requested number of characters per account.</param>
    /// <param name="gameConfigurationLimit">Optional limit from the game configuration.</param>
    /// <returns>The effective characters per account.</returns>
    public static int ClampCharactersPerAccount(int requested, int? gameConfigurationLimit = null)
    {
        var limit = gameConfigurationLimit is > 0
            ? Math.Min(MaxCharactersPerAccountLimit, gameConfigurationLimit.Value)
            : MaxCharactersPerAccountLimit;
        return Math.Clamp(requested, 1, limit);
    }

    /// <summary>
    /// Whether bots may not warp to the map. Compared by map number: the definitions of the running maps
    /// and the ones referenced by this configuration aren't always the same instances.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns><c>True</c>, if the map is in <see cref="MapsForbiddenForBots"/>.</returns>
    /// <remarks>Deliberately a method, like <see cref="GetEffectiveCharactersPerAccount"/>.</remarks>
    public bool IsMapForbidden(GameMapDefinition? map)
        => map is not null && this.MapsForbiddenForBots.Any(m => m.Number == map.Number);

    /// <summary>
    /// Gets the effective, clamped number of characters per account.
    /// </summary>
    /// <param name="gameConfigurationLimit">
    /// Optional <see cref="DataModel.Configuration.GameConfiguration.MaximumCharactersPerAccount"/> limit;
    /// when positive, the returned count never exceeds it.
    /// </param>
    /// <returns>A value between 1 and <see cref="MaxCharactersPerAccountLimit"/>.</returns>
    /// <remarks>Deliberately a method: a get-only property would end up in the serialized plugin configuration JSON.</remarks>
    public int GetEffectiveCharactersPerAccount(int? gameConfigurationLimit = null)
        => ClampCharactersPerAccount(this.MaxCharactersPerAccount, gameConfigurationLimit);

    /// <summary>
    /// Gets the effective, clamped share of a server's player capacity which its bots may occupy.
    /// </summary>
    /// <returns>A value between 1 and 100.</returns>
    /// <remarks>Deliberately a method, like <see cref="GetEffectiveCharactersPerAccount"/>.</remarks>
    public int GetEffectiveBotCapacityPercent()
        => Math.Clamp(this.BotCapacityPercent, 1, 100);

    /// <summary>
    /// Gets the effective, clamped jewel stock a bot keeps of each usable kind.
    /// </summary>
    /// <returns>A value between 0 and 100.</returns>
    /// <remarks>Deliberately a method, like <see cref="GetEffectiveCharactersPerAccount"/>.</remarks>
    public int GetEffectiveJewelStockPerKind()
        => Math.Clamp(this.JewelStockPerKind, 0, 100);

    /// <summary>
    /// Gets the effective, clamped potion charges a bot stocks up to.
    /// </summary>
    /// <returns>A value between 10 and 255.</returns>
    /// <remarks>Deliberately a method, like <see cref="GetEffectiveCharactersPerAccount"/>.</remarks>
    public int GetEffectivePotionStockCharges()
        => Math.Clamp(this.PotionStockCharges, 10, 255);

    /// <summary>
    /// Parses <see cref="ProofOfConceptAccounts"/> into the distinct, trimmed login names.
    /// </summary>
    /// <returns>The list of login names.</returns>
    /// <remarks>Deliberately a method: a get-only property would end up in the serialized plugin configuration JSON.</remarks>
    public IReadOnlyList<string> ParseProofOfConceptAccounts()
        => this.ProofOfConceptAccounts
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>
    /// Fills in the numbers of a 1-click bot population preset (<see cref="HNMO.Interfaces.BotPresetsAndAntiKsPolicy"/>)
    /// bounded safely by <see cref="HNMO.Interfaces.BotPopulationCapacityAdvisor"/>, and follows its pattern.
    /// </summary>
    /// <param name="presetId">The population preset identifier.</param>
    /// <param name="maxPlayers">Maximum player capacity of the server.</param>
    /// <param name="hostBotLimit">The most bots which this host may have (see <see cref="BotLimit.Maximum"/>); <c>null</c>, if there is no limit.</param>
    /// <returns>The resolved preset profile.</returns>
    public HNMO.Interfaces.BotPopulationPresetProfile ApplyPopulationPreset(
        HNMO.Interfaces.BotPopulationPresetId presetId,
        int maxPlayers = 200,
        int? hostBotLimit = null)
    {
        var profile = HNMO.Interfaces.BotPresetsAndAntiKsPolicy.GetPreset(presetId);
        var (targetPeak, _) = HNMO.Interfaces.BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(
            profile,
            profile.PeakStartHourUtc,
            maxPlayers,
            hostBotLimit is null,
            hostBotLimit ?? 0);
        this.MaxCharactersPerAccount = Math.Clamp(profile.CharsPerAccount, 1, MaxCharactersPerAccountLimit);
        this.NumberOfAccounts = targetPeak / this.MaxCharactersPerAccount;
        this.BotCapacityPercent = Math.Clamp((int)Math.Round(profile.BotCapacityPct), 1, 100);
        this.CrowdPatternEnabled = true;
        this.CrowdPattern = presetId;
        return profile;
    }

    /// <summary>
    /// Picks a spawn gate on an allowed map when a class's home map is forbidden for bots.
    /// Prefers the lowest-level allowed warp destination, then any allowed class home map, and
    /// finally any active allowed map with a spawn gate.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="botConfiguration">The bot configuration.</param>
    /// <returns>An allowed spawn gate, or <c>null</c> if none exists.</returns>
    internal static ExitGate? FindAllowedSpawnGate(GameConfiguration configuration, BotConfiguration? botConfiguration)
    {
        if (configuration.WarpList
            .Where(w => w.Gate?.Map is { } map && botConfiguration?.IsMapForbidden(map) != true)
            .OrderBy(w => w.LevelRequirement)
            .Select(w => w.Gate!.Map!.ExitGates.FirstOrDefault(g => g.IsSpawnGate) ?? w.Gate)
            .FirstOrDefault() is { } warpMapGate)
        {
            return warpMapGate;
        }

        if (configuration.CharacterClasses
            .Where(c => c.HomeMap is { IsActive: true } map && botConfiguration?.IsMapForbidden(map) != true)
            .Select(c => c.HomeMap!.ExitGates.FirstOrDefault(g => g.IsSpawnGate))
            .FirstOrDefault(g => g is not null) is { } homeMapGate)
        {
            return homeMapGate;
        }

        return configuration.Maps
            .Where(m => m.IsActive && botConfiguration?.IsMapForbidden(m) != true)
            .Select(m => m.ExitGates.FirstOrDefault(g => g.IsSpawnGate))
            .FirstOrDefault(g => g is not null);
    }
}
