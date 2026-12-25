// <copyright file="CrywolfPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;

/// <summary>Lets the fight for Crywolf take place, and its result count everywhere. The classic realm doesn't have it.</summary>
[Guid("3E8B5C27-9D41-4A6F-B2C8-7F1D6E0A9B34")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CrywolfPlugIn_Name), Description = nameof(PlugInResources.CrywolfPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CrywolfPlugIn : IPeriodicTaskPlugIn, IScheduledPlugIn, IObjectAddedToMapPlugIn, IPlayerTalkToNpcPlugIn, IMonsterItemDropPlugIn, IExperienceCalculationPlugIn,
    ISupportCustomConfiguration<CrywolfEventDefinition>, ISupportDefaultCustomConfiguration
{
    // Another instance of the same plug-in, for example after a change of its settings, goes on with the same event.
    private static readonly ConditionalWeakTable<IGameContext, World> Worlds = [];
    private int _forcedStarts;

    /// <inheritdoc />
    public CrywolfEventDefinition? Configuration { get; set; }

    private CrywolfEventDefinition Settings => this.Configuration ??= CrywolfEventDefinition.CreateDefault();

    /// <summary>Gets the event of a running game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The event; <c>null</c> if it isn't there.</returns>
    public static CrywolfContext? GetContext(IGameContext gameContext) => Worlds.TryGetValue(gameContext, out var world) ? world.Context : null;

    /// <summary>Gets what a defended fortress adds to the chance to make the ticket for an event.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The addition in percent.</returns>
    public static byte GetChaosRateBenefit(IGameContext gameContext)
        => Worlds.TryGetValue(gameContext, out var world) && world.Context.IsBenefitActive ? world.Settings.ChaosRateBenefit : (byte)0;

    /// <inheritdoc />
    public object CreateDefaultConfig() => CrywolfEventDefinition.CreateDefault();

    /// <inheritdoc />
    public DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone) => this.Settings.GetNextStartUtc(utcNow, serverTimeZone);

    /// <inheritdoc />
    /// <remarks>During the event it goes to the next state, during the fight first to the coming of Balgass.</remarks>
    public void ForceStart() => Interlocked.Increment(ref this._forcedStarts);

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (gameContext.Realm == RealmKind.Classic)
        {
            return;
        }

        var forcedStarts = Volatile.Read(ref this._forcedStarts);
        var world = Worlds.GetValue(gameContext, _ => new(new(gameContext, this.Settings), this.Settings) { SeenForcedStarts = forcedStarts });
        var isForced = world.SeenForcedStarts != forcedStarts;
        world.SeenForcedStarts = forcedStarts;
        await world.Context.UpdateAsync(isForced).ConfigureAwait(false);
        if (world.HealthFactor != world.CurrentHealthFactor)
        {
            world.HealthFactor = world.CurrentHealthFactor;
            foreach (var monster in gameContext.Maps.SelectMany(x => x.GetObjects().OfType<Monster>()))
            {
                world.Adjust(monster);
            }
        }
    }

    /// <inheritdoc />
    public async ValueTask ObjectAddedToMapAsync(GameMap map, ILocateable addedObject)
    {
        if (addedObject is Player player)
        {
            if (map.Definition.Number == this.Settings.MapNumber && GetContext(player.GameContext) is { } context)
            {
                await context.ShowCurrentStateAsync(player).ConfigureAwait(false);
            }

            return;
        }

        if (addedObject is not NonPlayerCharacter npc || map.GameContext is not { } gameContext || !Worlds.TryGetValue(gameContext, out var world))
        {
            return;
        }

        if (map.Definition.Number == world.Settings.MapNumber)
        {
            await world.Context.RemoveCommonMonsterAsync(map, npc).ConfigureAwait(false);
        }

        if (npc is Monster monster && world.CurrentHealthFactor != 1)
        {
            world.Adjust(monster);
        }
    }

    /// <inheritdoc />
    public ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (GetContext(player.GameContext)?.IsHidden(npc) is true)
        {
            eventArgs.HasBeenHandled = true;
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask MonsterItemDropAsync(MonsterItemDropArgs args)
    {
        if (!args.Cancel
            && GetContext(args.Player.GameContext) is { IsPenaltyActive: true }
            && this.Settings.PenaltyJewels.Any(x => x.Group == args.Item.Definition?.Group && x.Number == args.Item.Definition.Number)
            && Rand.NextInt(0, 100) >= this.Settings.JewelDropPenaltyPercentage)
        {
            args.Cancel = true;
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args)
    {
        if (GetContext(args.Player.GameContext) is { IsPenaltyActive: true })
        {
            args.Experience = args.Experience * this.Settings.ExperiencePenaltyPercentage / 100;
        }

        return default;
    }

    /// <summary>What the plug-in knows of a running game.</summary>
    private sealed class World(CrywolfContext context, CrywolfEventDefinition settings)
    {
        private readonly ConditionalWeakTable<Monster, SimpleElement> _factors = [];

        public CrywolfContext Context => context;

        public CrywolfEventDefinition Settings => settings;

        public int SeenForcedStarts { get; set; }

        /// <summary>Gets or sets the factor for the health which the monsters have.</summary>
        public float HealthFactor { get; set; } = 1;

        /// <summary>Gets the factor for the health which they should have.</summary>
        public float CurrentHealthFactor => context.IsBenefitActive ? settings.MonsterHealthBenefitPercentage / 100f : 1;

        /// <summary>Changes the highest health. A living monster with more is set down to it; one with less keeps what it has.</summary>
        /// <param name="monster">The monster. One which a player has summoned, or whose place has a fixed health, isn't changed.</param>
        public void Adjust(Monster monster)
        {
            if (monster.SummonedBy is not null || monster.SpawnArea.MaximumHealthOverride is not null)
            {
                return;
            }

            this._factors.GetValue(monster, x =>
            {
                var element = new SimpleElement(1, AggregateType.Multiplicate);
                x.Attributes.AddElement(element, Stats.MaximumHealth);
                return element;
            }).Value = this.CurrentHealthFactor;
            monster.LimitHealth();
        }
    }
}
