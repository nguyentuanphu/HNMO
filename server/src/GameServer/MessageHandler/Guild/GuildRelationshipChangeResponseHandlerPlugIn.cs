// <copyright file="GuildRelationshipChangeResponseHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Guild;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Guild;
using HNMO.Network.Packets.ClientToServer;
using HNMO.PlugIns;
using ViewGuildRelationshipRequestType = HNMO.GameLogic.Views.Guild.GuildRelationshipRequestType;
using ViewGuildRelationshipType = HNMO.GameLogic.Views.Guild.GuildRelationshipType;

/// <summary>
/// Handler for guild relationship change response packets (C1 E6) — the target guild master's answer.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GuildRelationshipChangeResponseHandlerPlugIn_Name), Description = nameof(PlugInResources.GuildRelationshipChangeResponseHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A2B3C4D5-E6F7-4A8B-9C0D-1E2F3A4B5C6D")]
internal class GuildRelationshipChangeResponseHandlerPlugIn : IPacketHandlerPlugIn
{
    private readonly GuildRelationshipChangeAction _action = new();

    /// <inheritdoc/>
    public bool IsEncryptionExpected => false;

    /// <inheritdoc/>
    public byte Key => GuildRelationshipChangeResponse.Code;

    /// <inheritdoc/>
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (packet.Length < GuildRelationshipChangeResponse.Length)
        {
            return;
        }

        GuildRelationshipChangeResponse response = packet;
        if (response.RelationshipType is not (GuildRelationshipType.Alliance or GuildRelationshipType.Hostility)
            || response.RequestType is not (GuildRequestType.Join or GuildRequestType.Leave))
        {
            return;
        }

        await this._action.ProcessResponseAsync(
            player,
            response.TargetPlayerId,
            (ViewGuildRelationshipType)(byte)response.RelationshipType,
            (ViewGuildRelationshipRequestType)(byte)response.RequestType,
            response.Response).ConfigureAwait(false);
    }
}
