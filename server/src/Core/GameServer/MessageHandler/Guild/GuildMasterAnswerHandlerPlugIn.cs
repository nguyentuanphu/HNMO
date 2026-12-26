// <copyright file="GuildMasterAnswerHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Answers the guild master, who has asked whether the player wants to found a guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildMasterAnswerHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildMasterAnswerHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3715C03E-9C77-4E43-9F6B-C1DB3A2C3233")]
public class GuildMasterAnswerHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly GuildMasterAnswerAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildMasterAnswer.Code;

    /// <inheritdoc />
    protected override int MinimumLength => GuildMasterAnswer.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.ProcessAnswerAsync(player, ((GuildMasterAnswer)packet).ShowCreationDialog ? Answer.ShowDialog : Answer.Cancel);
}
