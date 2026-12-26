// <copyright file="LogOutByCheatDetectionHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Login;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.Views.Login;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using Microsoft.Extensions.Logging;

/// <summary>Ends the game of a player whose client has found a cheat.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LogOutByCheatDetectionHandlerPlugIn_Name), Description = nameof(PlugInResources.LogOutByCheatDetectionHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("AE611B1E-3E3D-4189-B39C-79696D27BFBD")]
[BelongsToGroup(LogInOutGroup.GroupKey)]
public class LogOutByCheatDetectionHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly LogoutAction _action = new();

    /// <inheritdoc />
    public override byte Key => LogOutByCheatDetection.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        player.Logger.LogError("The client of {Player} has found a cheat and leaves.", player.Name);
        return this._action.LogoutAsync(player, LogoutType.CloseGame);
    }
}
