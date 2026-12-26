// <copyright file="GoldenArcherWindowExitHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Closes the window in which items are registered.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoldenArcherWindowExitHandlerPlugIn_Name), Description = nameof(PlugInResources.GoldenArcherWindowExitHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("ED982BA5-39A0-449D-BB11-4BD31C77926A")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class GoldenArcherWindowExitHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly CloseNpcDialogAction _action = new();

    /// <inheritdoc />
    public override byte Key => EventChipExitDialog.Code;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.CloseNpcDialogAsync(player);
}
