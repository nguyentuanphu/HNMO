// <copyright file="CastleSiegeLandOfTrialsGuardTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;

/// <summary>Lets the guard of the hunting zone of the castle tell who may enter, and for how much.</summary>
[Guid("3E2AD5FD-E5D0-4464-91EE-70DF686BBB6A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CastleSiegeLandOfTrialsGuardTalkPlugIn_Name), Description = nameof(PlugInResources.CastleSiegeLandOfTrialsGuardTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class CastleSiegeLandOfTrialsGuardTalkPlugIn : NpcTalkPlugInBase
{
    /// <inheritdoc />
    protected override async ValueTask AnswerAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (CastleSiegePlugIn.IsOnCastleMap(player) && CastleSiegePlugIn.GetContext(player.GameContext) is { } siege)
        {
            (eventArgs.HasBeenHandled, eventArgs.LeavesDialogOpen) = (true, true);
            await siege.ShowHuntZoneGuardAsync(player).ConfigureAwait(false);
        }
    }
}
