// <copyright file="SelupanIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using Microsoft.Extensions.Logging;

/// <summary>Decides for Selupan, which only fights with skills and doesn't walk.</summary>
/// <remarks>
/// Unconfirmed: its area skills only hit players, and only those in its own attack range; each try of a teleport draws a new distance;
/// the usual attack of <see cref="SelupanSkill.Freeze"/> isn't shown besides the animation of the skill.
/// </remarks>
public sealed class SelupanIntelligence : INpcIntelligence
{
    /// <summary>The number of the effect of a frozen player.</summary>
    public const short StunEffect = 61;

    private const short UsualTeleport = 6;
    private const int TeleportAttempts = 10;
    private static readonly TimeSpan TeleportDelay = TimeSpan.FromMilliseconds(500);

    private readonly Monster _selupan;
    private readonly RaklionEventDefinition _settings;
    private readonly IClock _clock;
    private readonly ISelupanEvent _event;
    private readonly Dictionary<SelupanSkill, AttackSkill> _attackSkills = [];
    private readonly SimpleElement _rage = new(0);
    private volatile ICombatant? _lastAttacker;
    private bool _hasFallen;
    private int _pattern;

    /// <summary>Initializes a new instance of the <see cref="SelupanIntelligence"/> class.</summary>
    /// <param name="selupan">Selupan.</param>
    /// <param name="settings">The settings, which count as long as it lives.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="skills">The stored skills.</param>
    /// <param name="selupanEvent">The event.</param>
    public SelupanIntelligence(Monster selupan, RaklionEventDefinition settings, IClock clock, IEnumerable<Skill> skills, ISelupanEvent selupanEvent)
    {
        (this._selupan, this._settings, this._clock, this._event) = (selupan, settings, clock, selupanEvent);
        selupan.Attributes.AddElement(this._rage, Stats.MinimumPhysBaseDmg);
        selupan.Attributes.AddElement(this._rage, Stats.MaximumPhysBaseDmg);
        var stored = skills.ToLookup(x => x.Number);
        foreach (var skill in Enum.GetValues<SelupanSkill>())
        {
            if (SelupanPattern.GetDamage(skill) is not { } damage)
            {
                continue;
            }

            if (stored[damage.Number].FirstOrDefault() is { } data)
            {
                var factor = Math.Max(damage.Factor, ((ICombatant)selupan).Attributes[CombatAttribute.SkillMultiplier]);
                this._attackSkills[skill] = data.ToAttackSkill() with { Attributes = new FinalFactor(factor) };
            }
            else
            {
                selupan.CurrentMap.Logger.LogWarning("Skill {Number} is missing, so {Skill} of Selupan does the usual damage.", damage.Number, skill);
            }
        }
    }

    private double HealthPercentage => 100.0 * this._selupan.CurrentHealth / this.MaximumHealth;

    private int MaximumHealth => Math.Max(1, (int)this._selupan.Attributes[Stats.MaximumHealth]);

    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        // The property is false for a stunned, a sleeping and a frozen one.
        var canAct = this._selupan.CanWalk;
        if (!this._hasFallen)
        {
            if (!canAct)
            {
                return this._settings.SelupanSkillDelay;
            }

            this._hasFallen = true;
            await this.UseAsync(SelupanSkill.Fall, null).ConfigureAwait(false);
            await this.RefreshPatternAsync().ConfigureAwait(false);
            return this._settings.SelupanSkillDelay;
        }

        await this.RefreshPatternAsync().ConfigureAwait(false);
        if (canAct && this.SelectTarget() is { } target)
        {
            await this.UseAsync(this.DrawSkill(), target).ConfigureAwait(false);
        }

        return this._settings.SelupanSkillDelay;
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker) => this._lastAttacker = attacker;

    /// <inheritdoc />
    public void Forget() => this._lastAttacker = null;

    /// <summary>Uses a skill.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="target">The target. Skills which don't need one ignore it.</param>
    /// <returns>The task.</returns>
    public async ValueTask UseAsync(SelupanSkill skill, IAttackable? target)
    {
        switch (skill)
        {
            case SelupanSkill.Poison or SelupanSkill.IceStorm or SelupanSkill.IceStrike when target is not null:
                var center = target.Position;
                await this.ShowAsync(skill, target).ConfigureAwait(false);
                await this.HitPlayersAsync(skill, x => NpcAttack.IsInRange(center, x.Position, this._settings.AreaSkillRadius), skill == SelupanSkill.IceStrike ? this._settings.IceStrikePushDistance : 0).ConfigureAwait(false);
                break;
            case SelupanSkill.Freeze when target is not null:
                await this.ShowAsync(skill, target).ConfigureAwait(false);
                await this.FreezeAsync(target).ConfigureAwait(false);
                break;
            case SelupanSkill.Fall:
                await this.ShowAsync(skill, null).ConfigureAwait(false);
                await this.HitPlayersAsync(skill, x => this._selupan.Position.EuclideanDistanceTo(x.Position) < this._settings.FallRadius, this._settings.FallPushDistance).ConfigureAwait(false);
                break;
            case SelupanSkill.Teleport:
                await this.TeleportAsync().ConfigureAwait(false);
                break;
            case SelupanSkill.Heal:
                await this.ShowAsync(skill, null).ConfigureAwait(false);
                this._selupan.Heal((uint)((long)this._selupan.CurrentHealth * this._settings.HealPercentage / 100));
                break;
            case SelupanSkill.Summon:
                await this.ShowAsync(skill, null).ConfigureAwait(false);
                await this._event.SummonAsync().ConfigureAwait(false);
                break;
            case SelupanSkill.Invincibility:
                await this.ShowAsync(skill, null).ConfigureAwait(false);
                this._selupan.InvulnerableUntil = this._clock.UtcNow + this._settings.InvincibilityDuration;
                break;
            default:
                // Without a target there is nothing to do.
                break;
        }
    }

    private SelupanSkill DrawSkill()
    {
        var skills = SelupanPattern.GetSkills(this._settings, this._pattern).Where(x => this.IsUseful(x.Skill)).ToList();
        var draw = this._selupan.Random.NextInt(0, skills.Sum(x => x.Weight));
        return skills.First(x => (draw -= x.Weight) < 0).Skill;
    }

    private bool IsUseful(SelupanSkill skill) => skill switch
    {
        SelupanSkill.Heal => this._selupan.CurrentHealth < this.MaximumHealth,
        SelupanSkill.Summon => this._event.IsHelperMissing,
        SelupanSkill.Invincibility => this._clock.UtcNow >= this._selupan.InvulnerableUntil,
        _ => true,
    };

    /// <summary>Selects the last attacker, or else the nearest one. Whoever is in the attack range also sees Selupan.</summary>
    private IAttackable? SelectTarget()
    {
        if (this._lastAttacker is IAttackable attacker && this.IsValid(attacker))
        {
            return attacker;
        }

        return this._selupan.CurrentMap.GetAttackablesInRange(this._selupan.Position, this._selupan.Definition.AttackRange + 1)
            .Where(this.IsValid)
            .MinBy(x => x.Position.EuclideanDistanceSquaredTo(this._selupan.Position));
    }

    private bool IsValid(IAttackable target)
        => target is { Kind: CombatantKind.Player or CombatantKind.SummonedMonster, IsAlive: true, IsTeleporting: false, IsInvisible: false, IsInSafezone: false }
            && target.CurrentMap == this._selupan.CurrentMap
            && NpcAttack.IsInRange(this._selupan.Position, target.Position, this._selupan.Definition.AttackRange);

    private async ValueTask RefreshPatternAsync()
    {
        var pattern = SelupanPattern.Get(this._settings, this.HealthPercentage);
        if (!this._selupan.IsAlive || pattern == this._pattern)
        {
            return;
        }

        this._pattern = pattern;
        this._rage.Value = SelupanPattern.GetBerserkLevel(this._settings, pattern) * this._settings.BerserkDamagePerLevel;
        await this._event.ShowPatternAsync(pattern).ConfigureAwait(false);
    }

    private ValueTask ShowAsync(SelupanSkill skill, IAttackable? target)
        => this.NotifyAsync(x => x.ShowAsync<IRaklionEventViewPlugIn>(view => view.ShowSelupanSkillAsync(this._selupan, target, skill)));

    private async ValueTask NotifyAsync(Func<IWorldObserver, ValueTask> show) => await this._selupan.CurrentMap.NotifyAsync(this._selupan, show).ConfigureAwait(false);

    private async ValueTask HitPlayersAsync(SelupanSkill skill, Func<Player, bool> isHit, int pushDistance)
    {
        foreach (var player in this._selupan.CurrentMap.GetObjects().OfType<Player>().Where(x => this.IsValid(x) && isHit(x)).ToList())
        {
            await (this._attackSkills.TryGetValue(skill, out var data) ? this._selupan.HitAsync(player, data) : this._selupan.HitAsync(player)).ConfigureAwait(false);
            await this.PushAsync(player, pushDistance).ConfigureAwait(false);
        }
    }

    private ValueTask PushAsync(Player player, int distance)
    {
        if (distance == 0
            || player is not { IsAlive: true, Attributes: { } attributes, SelectedCharacter.CharacterClass: { } kind }
            || player.CurrentMap != this._selupan.CurrentMap
            || attributes[Stats.IsStunned] > 0
            || attributes[Stats.IsFrozen] > 0)
        {
            return default;
        }

        var place = SkillPush.GetPosition(this._selupan.Position, player.Position, this._settings.GetPushDistance(kind.Number, distance), this._selupan.CurrentMap.Terrain, this._selupan.Random, true);
        return place == player.Position ? default : player.MoveAsync(place);
    }

    private async ValueTask FreezeAsync(IAttackable target)
    {
        await this._selupan.HitAsync(target).ConfigureAwait(false);
        if (target is { IsAlive: true, MagicEffectList: { } effects })
        {
            await effects.AddEffectAsync(new MagicEffect(new() { Number = StunEffect, StopByDeath = true }, this._settings.FreezeDuration, [new(Stats.IsStunned, new ConstantElement(1))])).ConfigureAwait(false);
        }
    }

    private async ValueTask TeleportAsync()
    {
        if (this.DrawPlace() is not { } place)
        {
            return;
        }

        await this.ShowAsync(SelupanSkill.Teleport, null).ConfigureAwait(false);
        await this.NotifyAsync(x => x.ShowAsync<IShowSkillAnimationPlugIn>(view => view.ShowSkillAnimationAsync(this._selupan, this._selupan, UsualTeleport, true))).ConfigureAwait(false);

        // The next skill doesn't wait for it.
        _ = this.ArriveAsync(place);
    }

    private Point? DrawPlace()
    {
        var (random, terrain) = (this._selupan.Random, this._selupan.CurrentMap.Terrain);
        for (var i = 0; i < TeleportAttempts; i++)
        {
            var distance = random.NextInt(this._settings.TeleportMinimumDistance, this._settings.TeleportMaximumDistance + 1);
            var x = this._selupan.Position.X + (random.NextInt(0, 2) == 0 ? -distance : distance);
            var y = this._selupan.Position.Y + (random.NextInt(0, 2) == 0 ? -distance : distance);
            if (x is >= byte.MinValue and <= byte.MaxValue && y is >= byte.MinValue and <= byte.MaxValue && terrain.WalkMap[x, y] && !terrain.SafezoneMap[x, y])
            {
                return new((byte)x, (byte)y);
            }
        }

        return null;
    }

    private async Task ArriveAsync(Point place)
    {
        try
        {
            await this._clock.Delay(TeleportDelay).ConfigureAwait(false);
            if (this._selupan.IsAlive)
            {
                await this._selupan.MoveAsync(place).ConfigureAwait(false);
            }
        }
        catch (Exception exception)
        {
            this._selupan.CurrentMap.Logger.LogError(exception, "Selupan couldn't teleport.");
        }
    }

    /// <summary>The attributes of a skill which only has a factor for the final damage.</summary>
    private sealed class FinalFactor(float factor) : ICombatAttributes
    {
        public float this[CombatAttribute attribute] => attribute == CombatAttribute.SkillFinalMultiplier ? factor : 0;
    }
}
