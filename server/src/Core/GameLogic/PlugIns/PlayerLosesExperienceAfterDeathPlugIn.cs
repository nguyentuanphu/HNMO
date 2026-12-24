// <copyright file="PlayerLosesExperienceAfterDeathPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Crywolf;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Takes experience from a player who was killed by a monster, but never a level.</summary>
/// <remarks>During the fight for the fortress of Crywolf nobody loses any there. The client learns the new value with the return.</remarks>
[Guid("CA9EACAC-1BD4-44BA-9187-C9F2CEF4E254")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PlayerLosesExperienceAfterDeathPlugIn_Name), Description = nameof(PlugInResources.PlayerLosesExperienceAfterDeathPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class PlayerLosesExperienceAfterDeathPlugIn : IAttackableGotKilledPlugIn, ISupportCustomConfiguration<PlayerLosesExperienceAfterDeathPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public PlayerLosesExperienceAfterDeathPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => PlayerLosesExperienceAfterDeathPlugInConfiguration.CreateDefault();

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (!HasPenalty(killed, killer, out var player) || CrywolfPlugIn.GetContext(player.GameContext)?.IsFightAt(player.CurrentMap) is true)
        {
            return default;
        }

        var configuration = this.Configuration ??= PlayerLosesExperienceAfterDeathPlugInConfiguration.CreateDefault();
        return player.LoseExperienceAsync(configuration.GetPercentage);
    }

    /// <summary>Determines whether a death has a penalty at all.</summary>
    /// <param name="killed">Who was killed.</param>
    /// <param name="killer">Who caused it.</param>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if a monster has killed a player without protection outside of a mini game.</returns>
    /// <remarks>A summoned monster is a monster too; a trap isn't one.</remarks>
    internal static bool HasPenalty(IAttackable killed, ICombatant killer, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Player? player)
    {
        player = killed as Player;
        return killer is Monster && player is { CurrentMiniGame: null, Attributes: { } attributes } && attributes[Stats.DeathPenaltyProtection] <= 0;
    }
}
