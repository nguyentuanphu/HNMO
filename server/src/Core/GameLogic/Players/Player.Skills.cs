// <copyright file="Player.Skills.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AnimationCounters;
using HNMO.GameLogic.Skills;
using HNMO.Pathfinding;

/// <summary>The part of a player which has to do with the use of skills.</summary>
public partial class Player
{
    private readonly Lock _skillLock = new();
    private ComboStateMachine? _combo;
    private SkillCancellationTokenSource? _charge;
    private SkillCancellationTokenSource? _channel;
    private Monster? _summon;

    /// <summary>Gets the areas on which the player just used skills. The client may only name targets there.</summary>
    public SkillHitValidator SkillHitValidator => field ??= new(
        this.GameContext.Clock,
        this.GameContext.PlugInManager.GetStrategy<short, ISkillAnimationCounterStrategy>,
        () => new FeaturePlugInContainer(this.GameContext.PlugInManager).GetPlugIn<SpeedHackDetectPlugIn>()?.Configuration);

    /// <summary>Gets the monster which fights for the player.</summary>
    public Monster? Summon => Volatile.Read(ref this._summon);

    /// <summary>Gets the progress of the combo.</summary>
    internal ComboStage ComboStage
    {
        get
        {
            lock (this._skillLock)
            {
                return this._combo?.Stage ?? ComboStage.Initial;
            }
        }
    }

    /// <summary>Lets a monster fight for the player. It takes the place of the last one.</summary>
    /// <param name="definition">The kind of monster.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: it appears on a free tile next to the player, and the last one disappears.</remarks>
    public async ValueTask SummonAsync(MonsterDefinition definition)
    {
        if (this.CurrentMap is not { } map)
        {
            return;
        }

        var place = map.Terrain.RandomWalkableCoordinate(TileArea.Around(this.Position, 1), this._random) ?? this.Position;
        var area = new MonsterSpawnArea { MonsterDefinition = definition, GameMap = map.Definition, X1 = place.X, X2 = place.X, Y1 = place.Y, Y2 = place.Y, Quantity = 1 };
        var summon = new Monster(area, definition, map, this.GameContext.Realm, x => new SummonedMonsterIntelligence(x, this), this.GameContext.Clock, this._random) { SummonedBy = this };
        if (this.Attributes is { } ownerAttributes)
        {
            ApplySummonBonuses(summon.Attributes, ownerAttributes);
        }

        await RemoveSummonAsync(Interlocked.Exchange(ref this._summon, summon)).ConfigureAwait(false);
        await summon.SpawnAsync().ConfigureAwait(false);
        if (this.CurrentMap != map)
        {
            // The player left meanwhile, perhaps before the monster was there.
            Interlocked.CompareExchange(ref this._summon, null, summon);
            await RemoveSummonAsync(summon).ConfigureAwait(false);
        }
    }

    /// <summary>Sends the monster away which fights for the player.</summary>
    /// <returns>The task.</returns>
    public ValueTask DismissSummonAsync() => RemoveSummonAsync(Interlocked.Exchange(ref this._summon, null));

    /// <summary>Counts a skill for the combo of the class.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if it completes a combo.</returns>
    /// <remarks>Unconfirmed: a strengthened skill counts like the one which it replaces, and each step after the first one is a second step.</remarks>
    internal bool RegisterForCombo(SkillEntry skill)
    {
        if (this.SelectedCharacter?.CharacterClass?.ComboDefinition is not { } combo || this.Attributes is not { } attributes || attributes[Stats.IsSkillComboAvailable] <= 0)
        {
            return false;
        }

        var known = this.SkillList?.GetWithReplaced(skill).Select(x => x.Skill).ToList() ?? [];
        var step = combo.Steps.FirstOrDefault(x => known.Contains(x.Skill));
        lock (this._skillLock)
        {
            this._combo ??= new(this.GameContext.Clock);
            return this._combo.RegisterSkill(known[^1]!.Number, Math.Min(step?.Order ?? 0, 2));
        }
    }

    /// <summary>Takes mana, ability or other values for a skill, all or nothing.</summary>
    /// <param name="costs">The costs.</param>
    /// <returns><c>false</c>, if there isn't enough.</returns>
    internal bool TryPay(IReadOnlyList<(AttributeDefinition Attribute, float Amount)> costs) => this._loaded?.Fight.TryPay(costs) is true;

    /// <summary>Lets the player pay for an Electric Spike of a party member nearby.</summary>
    internal void ShareElectricSpike() => this._loaded?.Fight.ShareElectricSpike();

    /// <summary>Takes away a share of a value, for example of the mana. Nothing is rounded.</summary>
    /// <param name="attribute">The value.</param>
    /// <param name="percentage">The share in percent.</param>
    internal void TakeShare(AttributeDefinition attribute, float percentage) => this._loaded?.Fight.TakeShare(attribute, percentage);

    /// <summary>Lets the effect of a skill work on somebody, without an attack.</summary>
    /// <param name="target">The target.</param>
    /// <param name="skill">The skill.</param>
    /// <returns><c>true</c>, if the effect works.</returns>
    internal ValueTask<bool> ApplyEffectAsync(IAttackable target, AttackSkill skill) => this._loaded?.Attack.ApplyEffectAsync(target, skill) ?? new(false);

    /// <summary>Gets what an effect of this player changes, for effects which work at once.</summary>
    /// <param name="definition">The kind of effect.</param>
    /// <returns>The attributes and the values.</returns>
    internal IReadOnlyList<(AttributeDefinition Attribute, float Value)> GetEffectValues(MagicEffectDefinition definition) => this._loaded?.Attack.GetEffectValues(definition) ?? [];

    /// <summary>Adds something at once to health, mana, shield or ability.</summary>
    /// <param name="current">The attribute.</param>
    /// <param name="maximum">Its maximum.</param>
    /// <param name="amount">The amount.</param>
    internal void Recover(AttributeDefinition current, AttributeDefinition maximum, double amount) => this._loaded?.Fight.Recover(current, maximum, amount);

    /// <summary>Does work which goes on after the action of the client. Errors are logged.</summary>
    /// <param name="work">The work.</param>
    internal void RunInBackground(Func<ValueTask> work) => _ = BackgroundWork.StartAsync(() => this.RunLoggedAsync(work));

    /// <summary>Goes to another place of the map in an instant.</summary>
    /// <param name="target">The place.</param>
    /// <returns>The task.</returns>
    internal ValueTask TeleportAsync(Point target) => this._movement.TeleportAsync(target);

    /// <summary>Begins to charge a skill. Another one which is just charged ends without an effect.</summary>
    /// <returns>What ends the charge.</returns>
    internal SkillCancellationTokenSource BeginCharge()
    {
        var source = new SkillCancellationTokenSource();
        _ = Interlocked.Exchange(ref this._charge, source)?.CancelAsync();
        return source;
    }

    /// <summary>Gets a value indicating whether a charge is still the current one.</summary>
    /// <param name="source">What ends the charge.</param>
    /// <returns><c>false</c>, if it was released or another one took its place.</returns>
    internal bool EndCharge(SkillCancellationTokenSource source) => Interlocked.CompareExchange(ref this._charge, null, source) == source;

    /// <summary>Releases the skill which is just charged.</summary>
    /// <param name="targetId">The number of the target which the client named.</param>
    internal void ReleaseCharge(ushort? targetId) => Volatile.Read(ref this._charge)?.CancelWithExtraTarget(targetId);

    /// <summary>Begins a skill which takes time and ends when the player is disturbed.</summary>
    /// <returns>It's cancelled when the player moves, is hurt, dies, leaves the map or begins again.</returns>
    internal CancellationToken BeginChannel()
    {
        var source = new SkillCancellationTokenSource();
        _ = Interlocked.Exchange(ref this._channel, source)?.CancelAsync();
        return source.Token;
    }

    /// <summary>Disturbs a skill which takes time. Whoever waits for it goes on elsewhere, so locks don't matter.</summary>
    internal void Disturb() => _ = Interlocked.Exchange(ref this._channel, null)?.CancelAsync();

    private static void ApplySummonBonuses(MonsterAttributeHolder summonAttributes, IAttributeSystem ownerAttributes)
    {
        var hpIncrease = ownerAttributes[Stats.SummonedMonsterHealthIncrease];
        if (hpIncrease > 0)
        {
            var factor = 1f + (hpIncrease > 1f ? hpIncrease / 100f : hpIncrease);
            summonAttributes.AddElement(new SimpleElement(factor, AggregateType.Multiplicate), Stats.MaximumHealth);
        }

        var defenseIncrease = ownerAttributes[Stats.SummonedMonsterDefenseIncrease];
        if (defenseIncrease > 0)
        {
            var factor = 1f + (defenseIncrease > 1f ? defenseIncrease / 100f : defenseIncrease);
            summonAttributes.AddElement(new SimpleElement(factor, AggregateType.Multiplicate), Stats.DefenseBase);
        }

        var attackIncrease = ownerAttributes[Stats.SummonedMonsterAttackIncrease];
        if (attackIncrease > 0)
        {
            var factor = 1f + (attackIncrease > 1f ? attackIncrease / 100f : attackIncrease);
            summonAttributes.AddElement(new SimpleElement(factor, AggregateType.Multiplicate), Stats.MinimumPhysBaseDmg);
            summonAttributes.AddElement(new SimpleElement(factor, AggregateType.Multiplicate), Stats.MaximumPhysBaseDmg);
        }
    }

    private static async ValueTask RemoveSummonAsync(Monster? summon)
    {
        if (summon is not null)
        {
            await summon.CurrentMap.RemoveAsync(summon).ConfigureAwait(false);
            summon.Dispose();
        }
    }
}
