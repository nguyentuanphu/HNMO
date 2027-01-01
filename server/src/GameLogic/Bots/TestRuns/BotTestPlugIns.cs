// <copyright file="BotTestPlugIns.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Reflection;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BufferNpc;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.FixedItemOptions;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Resets;
using HNMO.PlugIns;

/// <summary>
/// Names the plug-ins which work in the world of a test run.
/// </summary>
/// <remarks>
/// Many plug-ins keep a state for the whole server, in the save folder or in shared data (rankings, coins, missions, guild
/// ladder, market, news). A test run must never touch it, so nothing works there which isn't named here, and a plug-in which
/// is added later is off until somebody looked at it. The ones here only change what is in their own world.
/// </remarks>
internal static class BotTestPlugIns
{
    /// <summary>The skills, the potions and jewels, and what happens when an item is dropped or carried.</summary>
    private static readonly HashSet<string?> Namespaces =
    [
        typeof(RecoverConsumeHandlerPlugIn).Namespace,
        typeof(TwistingSlashMasterySkillPlugIn).Namespace,
        typeof(LostMapDroppedPlugIn).Namespace,
        typeof(PlugIns.AnimationCounters.EvilSpiritAnimationCounterStrategy).Namespace,
    ];

    private static readonly HashSet<Type> Types =
    [
        // The bots.
        typeof(BotRevengePlugIn),
        typeof(BotSelfDefensePlugIn),
        typeof(BotSkillProgressionPlugIn),
        typeof(MuHelperFeaturePlugIn),
        typeof(BotTestKillCounter),
        typeof(BotTestFightRules),

        // The rules of the game, as the host set them.
        typeof(BufferNpcPlugIn),
        typeof(ChaosRatesPlugIn),
        typeof(CombatLimitsPlugIn),
        typeof(DifficultyPlugIn),
        typeof(DurabilityDecayPlugIn),
        typeof(FixedItemOptionsPlugIn),
        typeof(LearnSkillsByLevelPlugIn),
        typeof(MapRulesPlugIn),
        typeof(MonsterAiPlugIn),
        typeof(MonsterAmountPlugIn),
        typeof(MonsterAttributeScaler),
        typeof(PetExperiencePlugIn),
        typeof(PlayerLosesExperienceAfterDeathPlugIn),
        typeof(PlayerLosesMoneyAfterDeathPlugIn),
        typeof(QuestMonsterKillCountPlugIn),
        typeof(RateTuningPlugIn),
        typeof(ResetFeaturePlugIn),
        typeof(SelfDefensePlugIn),
        typeof(ShieldRecoveryHiatusPlugIn),
        typeof(UpdateIsInSafezoneAfterPlayerMoved),
        typeof(Pet.UpdatePetCommandManagerOnItemMovePlugIn),
    ];

    private static readonly Lazy<HashSet<Guid>> AllowedIds = new(FindAllowed);

    /// <summary>
    /// Whether a plug-in works in the world of a test run.
    /// </summary>
    /// <param name="plugInId">The identifier of the plug-in.</param>
    /// <returns><c>true</c> when it does.</returns>
    public static bool IsAllowed(Guid plugInId) => AllowedIds.Value.Contains(plugInId);

    private static HashSet<Guid> FindAllowed()
        => [.. typeof(BotTestPlugIns).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false } && type.GetCustomAttribute<PlugInAttribute>() is not null && Namespaces.Contains(type.Namespace))
            .Concat(Types)
            .Select(type => type.GUID)];
}
