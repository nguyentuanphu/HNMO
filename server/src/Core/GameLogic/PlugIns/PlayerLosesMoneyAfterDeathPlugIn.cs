// <copyright file="PlayerLosesMoneyAfterDeathPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Attributes;

/// <summary>Takes money from a player who was killed by a monster.</summary>
[Guid("E3A4D8DD-C017-4A44-853B-569B1F12C350")]
[PlugIn]
public class PlayerLosesMoneyAfterDeathPlugIn : IAttackableGotKilledPlugIn, ISupportCustomConfiguration<PlayerLosesMoneyAfterDeathPlugInConfiguration>, ISupportDefaultCustomConfiguration
{
    /// <inheritdoc />
    public PlayerLosesMoneyAfterDeathPlugInConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => PlayerLosesMoneyAfterDeathPlugInConfiguration.CreateDefault();

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (PlayerLosesExperienceAfterDeathPlugIn.HasPenalty(killed, killer, out var player) && player.Attributes is { } attributes)
        {
            var configuration = this.Configuration ??= PlayerLosesMoneyAfterDeathPlugInConfiguration.CreateDefault();
            var isMaster = player.SelectedCharacter?.CharacterClass?.IsMasterClass is true;
            if (configuration.GetLoss(isMaster, (int)attributes[isMaster ? Stats.MasterLevel : Stats.Level]) is { } loss)
            {
                player.LoseMoney(loss.InventoryMoneyLossPercentage, loss.VaultMoneyLossPercentage);
            }
        }

        return default;
    }
}
