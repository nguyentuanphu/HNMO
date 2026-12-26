// <copyright file="LogOutHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Lets a player leave the game, or go back to its characters or to the servers.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LogOutHandlerPlugIn_Name), Description = nameof(PlugInResources.LogOutHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("84108668-70A0-42F6-AA80-B43757F12836")]
[BelongsToGroup(LogInOutGroup.GroupKey)]
public class LogOutHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly LogoutAction _action = new();

    /// <inheritdoc />
    public override byte Key => LogOut.SubCode;

    /// <inheritdoc />
    public override bool IsEncryptionExpected => true;

    /// <inheritdoc />
    protected override int MinimumLength => LogOut.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.LogoutAsync(player, (LogoutType)((LogOut)packet).Type);
}
