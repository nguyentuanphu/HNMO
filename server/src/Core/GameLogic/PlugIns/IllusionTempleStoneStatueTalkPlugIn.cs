// <copyright file="IllusionTempleStoneStatueTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Gives the relic of the Illusion Temple to whoever talks to the statue first.</summary>
[Guid("3A1D6E82-5C47-4F0B-9A36-D81E4B27C590")]
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleStoneStatueTalkPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleStoneStatueTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class IllusionTempleStoneStatueTalkPlugIn : NpcTalkPlugInBase
{
    /// <inheritdoc />
    protected override short? DefaultNpcNumber => IllusionTempleGame.StatueNumber;

    /// <inheritdoc />
    protected override async ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (player.CurrentMiniGame is IllusionTempleGame game)
        {
            eventArgs.HasBeenHandled = true;
            await game.TryTakeRelicAsync(player, npc).ConfigureAwait(false);
        }
    }
}
