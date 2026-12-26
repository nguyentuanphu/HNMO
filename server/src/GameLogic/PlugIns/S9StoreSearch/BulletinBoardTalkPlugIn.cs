// <copyright file="BulletinBoardTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.S9StoreSearch;

using System.Runtime.InteropServices;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.PlugIns;

/// <summary>
/// Private Store Bulletin Board (Loren Market, NPC 651, Season 9) opens the Personal Store search window.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.BulletinBoardTalkPlugIn_Name), Description = nameof(PlugInResources.BulletinBoardTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B2C84E91-3D5A-4F62-9E17-8A4C6B2D9E10")]
public sealed class BulletinBoardTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short BulletinBoardNumber = 651;

    /// <summary>Gets or sets the Season 9 check (overridable in tests).</summary>
    internal static Func<bool> IsSeasonNineRealm { get; set; } = static () => HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (!IsSeasonNineRealm() || eventArgs.HasBeenHandled || npc.Definition.Number != BulletinBoardNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        eventArgs.LeavesDialogOpen = false;
        await S9StoreSearchService.OpenBoardAsync(player).ConfigureAwait(false);
    }
}
