// <copyright file="ChatCommandGroupHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameServer.Properties;
using HNMO.Interfaces;
using Microsoft.Extensions.Logging;

/// <summary>The packets of HNMO, of which the first one asks for the chat commands.</summary>
/// <remarks>All packets behind that one do something, so they have limits: none of them works while a trade or crafting is open, and only a few work in the Arena.</remarks>
/// <param name="clientVersionProvider">Knows the version of the client.</param>
/// <param name="manager">The plug-ins.</param>
/// <param name="loggerFactory">Makes the loggers.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ChatCommandGroupHandlerPlugIn_Name), Description = nameof(PlugInResources.ChatCommandGroupHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2F1B5B26-2E22-4E7D-9C8B-1C6E5B7A9D40")]
[MinimumClient(0, 97, ClientLanguage.Invariant)]
public class ChatCommandGroupHandlerPlugIn(IClientVersionProvider clientVersionProvider, PlugInManager manager, ILoggerFactory loggerFactory)
    : GroupPacketHandlerPlugIn(clientVersionProvider, manager, loggerFactory)
{
    /// <summary>The code of the group.</summary>
    internal const byte GroupKey = 0xF5;

    private const byte FirstLimited = 0x02;

    private static readonly HnmoPacketRateLimiter RateLimiter = new(40, 20.0);

    /// <inheritdoc />
    public override byte Key => GroupKey;

    /// <inheritdoc />
    public override ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        => player is Player sender && IsAllowed(sender, packet.Span) ? base.HandlePacketAsync(player, packet) : default;

    private static bool IsAllowed(Player player, Span<byte> packet)
    {
        if (packet.Length == 0)
        {
            return false;
        }

        var index = packet[0] % 2 == 1 ? 3 : 4;
        return packet.Length > index
            && (packet[index] < FirstLimited
                || (player.BackupInventory is null
                    && (player.GameContext.Realm != RealmKind.Arena || IsAllowedInArena(packet[index]))
                    && RateLimiter.TryTake(player)));
    }

    /// <summary>In the Arena, players can log in with a ticket, travel back and report bugs.</summary>
    private static bool IsAllowedInArena(byte code) => code is 0x24 or 0x52 or 0x54;
}
