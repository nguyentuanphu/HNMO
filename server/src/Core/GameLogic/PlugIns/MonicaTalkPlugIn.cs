// <copyright file="MonicaTalkPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Handles Monica (#682) NPC talk for opening Muun stone exchange.</summary>
[Guid("b5d3a7e2-4c19-48f6-9e0a-6a2f1c83d7b4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MonicaTalkPlugIn_Name), Description = nameof(PlugInResources.MonicaTalkPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class MonicaTalkPlugIn : IPlayerTalkToNpcPlugIn
{
    private const short DefaultMonicaNpcNumber = 682;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled)
        {
            return;
        }

        var s9 = SeasonNineSystemsPlugIn.Find(player.GameContext);
        var expectedNumber = (short)(s9?.Configuration?.MuunExchangeNpcNumber is > 0 and var configured ? configured : DefaultMonicaNpcNumber);
        if (npc.Definition.Number != expectedNumber)
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        if (s9 is not null && s9.IsActiveFor(player) && (s9.Configuration ??= new()).MuunEnabled && s9.Configuration.MuunExchangeEnabled)
        {
            await s9.SendMuunStateAsync(player, requested: true, message: "exchange").ConfigureAwait(false);
            return;
        }

        var off = player.GetText("Muun exchange is currently off.", "Đổi Đá Tiến Hóa Muun hiện đang tắt.");
        player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(off, npc));
    }
}
