// <copyright file="HnmoTicketLoginHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Handles F5:24 ticket-based login requests while on the login screen.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoTicketLoginHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoTicketLoginHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000009")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoTicketLoginHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly HnmoPacketRateLimiter _limiter = new(10, 2);
    private readonly LoginAction _loginAction = new();

    /// <inheritdoc />
    public byte Key => 0x24;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsLoginScreen(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 52)
            || !this._limiter.TryTake(sender))
        {
            return default;
        }

        HnmoTicketLogin message = packet;
        var username = message.Username;
        var ticket = message.Ticket;
        if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(ticket))
        {
            return default;
        }

        return this._loginAction.LoginWithTicketAsync(sender, username.Trim(), ticket.Trim());
    }
}