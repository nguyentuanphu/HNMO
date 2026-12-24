// <copyright file="SelupanIntelligence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Skills;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;

/// <summary>Decides for Selupan, which only fights with skills.</summary>
/// <param name="selupan">Selupan.</param>
/// <param name="settings">The settings.</param>
/// <param name="clock">The clock.</param>
/// <param name="setPattern">Is called with each new pattern.</param>
/// <param name="summon">Brings the monsters which Selupan calls.</param>
/// <remarks>
/// Unconfirmed: each skill is drawn with the same chance; without a player in sight it does nothing; it doesn't walk; a healed Selupan
/// keeps its pattern; it goes to a place around a drawn player. Missing: what the poison and the ice do besides the damage.
/// </remarks>
public sealed class SelupanIntelligence(Monster selupan, RaklionEventDefinition settings, IClock clock, Func<int, ValueTask> setPattern, Func<ValueTask> summon) : INpcIntelligence
{
    private const int TeleportAttempts = 20;
    private int _pattern;

    private IEnumerable<Player> Players => selupan.CurrentMap.GetObjects().OfType<Player>().Where(x => x is { IsAlive: true, IsTeleporting: false, IsInSafezone: false });

    /// <inheritdoc />
    public async ValueTask<TimeSpan> ActAsync()
    {
        await this.RefreshPatternAsync().ConfigureAwait(false);
        var isSomebodyThere = this.Players.Any(x => NpcAttack.IsInRange(selupan.Position, x.Position, selupan.Definition.ViewRange));
        if (selupan.CanAttack && isSomebodyThere)
        {
            var skills = SelupanPattern.GetSkills(this._pattern);
            await this.UseAsync(skills[selupan.Random.NextInt(0, skills.Count)]).ConfigureAwait(false);
        }

        return settings.SkillInterval;
    }

    /// <inheritdoc />
    public void RegisterHit(ICombatant attacker)
    {
        // It attacks everybody.
    }

    /// <inheritdoc />
    public void Forget()
    {
        // It remembers nobody.
    }

    /// <summary>Uses a skill.</summary>
    /// <param name="skill">The skill.</param>
    /// <returns>The task.</returns>
    public async ValueTask UseAsync(SelupanSkill skill)
    {
        await selupan.CurrentMap.NotifyAsync(
            selupan,
            x => x.ShowAsync<IRaklionEventViewPlugIn>(view => view.ShowSelupanSkillAsync(selupan, null, skill))).ConfigureAwait(false);
        switch (skill)
        {
            case SelupanSkill.Fall:
                await this.HitAsync(x => selupan.Position.EuclideanDistanceTo(x.Position) < settings.FallRadius, x => this.PushAsync(x, settings.FallPushDistance)).ConfigureAwait(false);
                break;
            case SelupanSkill.IceStrike:
                await this.HitAsync(this.IsInReach, x => this.PushAsync(x, settings.IceStrikePushDistance)).ConfigureAwait(false);
                break;
            case SelupanSkill.Teleport:
                await this.TeleportAsync().ConfigureAwait(false);
                break;
            case SelupanSkill.Freeze:
                foreach (var player in this.Players.Where(this.IsInReach).ToList())
                {
                    await FreezeAsync(player, settings.FreezeDuration).ConfigureAwait(false);
                }

                break;
            case SelupanSkill.Heal:
                selupan.Heal((uint)((long)selupan.CurrentHealth * settings.HealPercentage / 100));
                break;
            case SelupanSkill.Summon:
                await summon().ConfigureAwait(false);
                break;
            case SelupanSkill.Invincibility:
                selupan.InvulnerableUntil = clock.UtcNow + settings.InvincibilityDuration;
                break;
            default:
                await this.HitAsync(this.IsInReach, _ => default).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Freezes a player.</summary>
    /// <remarks>Unconfirmed: the number of the effect is the one of the skill.</remarks>
    private static ValueTask FreezeAsync(Player player, TimeSpan duration)
        => player.MagicEffectList?.AddEffectAsync(new MagicEffect(new() { Number = (short)SelupanSkill.Freeze, StopByDeath = true }, duration, [new(Stats.IsFrozen, new ConstantElement(1))])) ?? default;

    private bool IsInReach(Player player) => NpcAttack.IsInRange(selupan.Position, player.Position, settings.SkillRadius);

    private async ValueTask RefreshPatternAsync()
    {
        var pattern = SelupanPattern.Get(100.0 * selupan.CurrentHealth / Math.Max(1, (int)selupan.Attributes[Stats.MaximumHealth]));
        if (!selupan.IsAlive || pattern <= this._pattern)
        {
            return;
        }

        var added = (SelupanPattern.GetBerserkLevel(pattern) - (this._pattern == 0 ? 0 : SelupanPattern.GetBerserkLevel(this._pattern))) * settings.DamagePerBerserkLevel;
        this._pattern = pattern;
        if (added > 0)
        {
            selupan.Attributes.AddElement(new ConstantElement(added), Stats.MinimumPhysBaseDmg);
            selupan.Attributes.AddElement(new ConstantElement(added), Stats.MaximumPhysBaseDmg);
        }

        await setPattern(pattern).ConfigureAwait(false);
    }

    private async ValueTask HitAsync(Func<Player, bool> isHit, Func<Player, ValueTask> then)
    {
        foreach (var player in this.Players.Where(isHit).ToList())
        {
            await selupan.HitAsync(player).ConfigureAwait(false);
            await then(player).ConfigureAwait(false);
        }
    }

    private ValueTask PushAsync(Player player, int distance)
    {
        if (!player.IsAlive || player.CurrentMap != selupan.CurrentMap || player.SelectedCharacter?.CharacterClass is not { } kind)
        {
            return default;
        }

        var place = SkillPush.GetPosition(selupan.Position, player.Position, settings.GetPushDistance(kind.Number, distance), selupan.CurrentMap.Terrain, selupan.Random);
        return place == player.Position ? default : player.MoveAsync(place);
    }

    private async ValueTask TeleportAsync()
    {
        var players = this.Players.Where(x => NpcAttack.IsInRange(selupan.Position, x.Position, selupan.Definition.ViewRange)).ToList();
        if (players.Count == 0)
        {
            return;
        }

        var center = players[selupan.Random.NextInt(0, players.Count)].Position;
        var range = settings.MaximumTeleportDistance;
        for (var i = 0; i < TeleportAttempts; i++)
        {
            var x = center.X + selupan.Random.NextInt(-range, range + 1);
            var y = center.Y + selupan.Random.NextInt(-range, range + 1);
            if (x is < byte.MinValue or > byte.MaxValue || y is < byte.MinValue or > byte.MaxValue || !selupan.CurrentMap.Terrain.WalkMap[x, y])
            {
                continue;
            }

            var place = new Point((byte)x, (byte)y);
            if (center.EuclideanDistanceTo(place) is var distance && distance >= settings.MinimumTeleportDistance && distance <= range)
            {
                await selupan.MoveAsync(place).ConfigureAwait(false);
                return;
            }
        }
    }
}
