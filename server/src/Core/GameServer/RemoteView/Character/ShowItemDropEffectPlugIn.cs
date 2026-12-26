// <copyright file="ShowItemDropEffectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Pathfinding;

/// <summary>Shows an effect at the place where a box was opened.</summary>
/// <param name="player">The player.</param>
/// <remarks>A swirl appears at somebody and not at a place, so that <see cref="ShowEffectPlugIn"/> shows it.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowItemDropEffectPlugIn_Name), Description = nameof(PlugInResources.ShowItemDropEffectPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("AA949D5E-0CC6-424E-8412-DE12EA294E33")]
public class ShowItemDropEffectPlugIn(RemotePlayer player) : IShowItemDropEffectPlugIn
{
    /// <inheritdoc />
    public ValueTask ShowEffectAsync(ItemDropEffect effect, Point targetCoordinates) => effect switch
    {
        ItemDropEffect.Fireworks => player.Connection.SendShowFireworksAsync(targetCoordinates.X, targetCoordinates.Y),
        ItemDropEffect.ChristmasFireworks => player.Connection.SendShowChristmasFireworksAsync(targetCoordinates.X, targetCoordinates.Y),
        ItemDropEffect.FanfareSound => player.Connection.SendPlayFanfareSoundAsync(targetCoordinates.X, targetCoordinates.Y),
        _ => default,
    };
}
