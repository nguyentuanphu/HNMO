// <copyright file="BloodCastleArchangelTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>The archangel in the blood castle takes the weapon back.</summary>
[Guid("93AC4541-4BB7-4833-A7B0-902AB9D87089")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BloodCastleArchangelTalkPlugIn_Name), Description = nameof(PlugInResources.BloodCastleArchangelTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class BloodCastleArchangelTalkPlugIn : NpcTalkPlugInBase
{
    /// <inheritdoc />
    protected override short? DefaultNpcNumber => BloodCastleGame.ArchangelNumber;

    /// <inheritdoc />
    protected override async ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (player.CurrentMiniGame is BloodCastleGame game)
        {
            eventArgs.HasBeenHandled = true;
            await game.TryHandOverAsync(player).ConfigureAwait(false);
        }
    }
}
