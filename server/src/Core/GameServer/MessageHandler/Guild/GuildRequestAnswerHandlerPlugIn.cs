// <copyright file="GuildRequestAnswerHandlerPlugIn.cs" company="HNMO">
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

/// <summary>Answers somebody who wants to join the guild.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildRequestAnswerHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildRequestAnswerHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("30828257-EC3A-4B99-981D-EC105FC5E82E")]
public class GuildRequestAnswerHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private const int NeededLength = 4;

    private readonly GuildRequestAnswerAction _action = new();

    /// <inheritdoc />
    public override byte Key => GuildJoinResponse.Code;

    /// <inheritdoc />
    protected override int MinimumLength => NeededLength;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.AnswerRequestAsync(player, ((GuildJoinResponse)packet).Accepted);
}
