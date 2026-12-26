// <copyright file="ConsumeSpecialItemPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows what a drink does. Other items have no such effect.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ConsumeSpecialItemPlugIn_Name), Description = nameof(PlugInResources.ConsumeSpecialItemPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A31546D8-BF79-43DD-872C-52F24EA9BCA9")]
public class ConsumeSpecialItemPlugIn(RemotePlayer player) : IConsumeSpecialItemPlugIn
{
    /// <inheritdoc />
    public ValueTask ConsumeSpecialItemAsync(Item item, ushort effectTimeInSeconds) => (item.Definition?.Group, item.Definition?.Number, item.Level) switch
    {
        (14, 9, _) => this.SendAsync(ConsumeItemWithEffect.ConsumedItemType.Ale, effectTimeInSeconds),
        (14, 7, 1) => this.SendAsync(ConsumeItemWithEffect.ConsumedItemType.PotionOfSoul, effectTimeInSeconds),
        _ => default,
    };

    private ValueTask SendAsync(ConsumeItemWithEffect.ConsumedItemType type, ushort seconds) => player.Connection.SendConsumeItemWithEffectAsync(type, seconds);
}
