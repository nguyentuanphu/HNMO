// <copyright file="CooldownSkillPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Skills;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.GameLogic.Attributes;

/// <summary>
/// A targeted skill with a cool time (the suites' <c>Delay</c> of the rank 6-9 active skills of the master tree): after a
/// cast which spent mana or AG, the player can't cast it again for <see cref="Cooldown"/>. The skill's strengthener, which
/// takes its place, uses the same plug-in and cool time. The cool times are kept in memory per Realm (<see cref="IGameContext"/>)
/// and character, so they survive relog, disconnect, logout/login, and device switches without leaking across characters or Realms.
/// </summary>
public abstract class CooldownSkillPlugInBase : TargetedSkillPluginBase
{
    private static readonly ConditionalWeakTable<IGameContext, ConcurrentDictionary<(Guid Character, short Skill), DateTime>> Cooldowns = new();

    /// <summary>
    /// Gets or sets the clock (tests).
    /// </summary>
    internal static Func<DateTime> UtcNow { get; set; } = () => DateTime.UtcNow;

    /// <summary>
    /// Gets the cool time.
    /// </summary>
    protected abstract TimeSpan Cooldown { get; }

    /// <summary>
    /// Gets the cool time (tests compare it with the skill data's <c>Delay</c>, <see cref="SkillDelays"/>).
    /// </summary>
    internal TimeSpan CoolTime => this.Cooldown;

    /// <summary>
    /// Determines whether the skill of the plug-in is cooling down for the player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="key">The skill number of the plug-in.</param>
    /// <returns><c>true</c>, if it can't be cast yet.</returns>
    public static bool IsCoolingDown(Player player, short key)
        => Cooldowns.TryGetValue(player.GameContext, out var map) && map.TryGetValue(CooldownKey(player, key), out var until) && UtcNow() < until;

    /// <inheritdoc />
    public override async ValueTask PerformSkillAsync(Player player, IAttackable target, ushort skillId)
    {
        if (IsCoolingDown(player, this.Key))
        {
            return;
        }

        var manaBefore = player.Attributes?[Stats.CurrentMana] ?? 0;
        var abilityBefore = player.Attributes?[Stats.CurrentAbility] ?? 0;
        await this.PerformCooledSkillAsync(player, target, skillId).ConfigureAwait(false);
        if ((player.Attributes?[Stats.CurrentMana] ?? 0) < manaBefore || (player.Attributes?[Stats.CurrentAbility] ?? 0) < abilityBefore)
        {
            Cooldowns.GetOrCreateValue(player.GameContext)[CooldownKey(player, this.Key)] = UtcNow() + this.Cooldown;
        }
    }

    /// <summary>
    /// Performs the skill; by default as <see cref="TargetedSkillDefaultPlugin"/> does.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="target">The target.</param>
    /// <param name="skillId">The skill number.</param>
    /// <returns>A task.</returns>
    protected virtual ValueTask PerformCooledSkillAsync(Player player, IAttackable target, ushort skillId)
        => new TargetedSkillDefaultPlugin().PerformSkillAsync(player, target, skillId);

    private static (Guid Character, short Skill) CooldownKey(Player player, short key)
        => (player.SelectedCharacter?.Id ?? Guid.Empty, key);
}
