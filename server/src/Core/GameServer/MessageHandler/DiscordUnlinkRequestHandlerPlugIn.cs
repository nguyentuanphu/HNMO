// <copyright file="DiscordUnlinkRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Discord;
using HNMO.GameServer.Properties;

/// <summary>Handles the request to remove the link with a user of Discord.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DiscordUnlinkRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DiscordUnlinkRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("AE310CAA-1876-453A-B3B4-58137915CF50")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class DiscordUnlinkRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly DiscordIntegrationAction _action = new();

    /// <inheritdoc />
    public byte Key => 0x06;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        => player is Player { SelectedCharacter: not null } asking ? this._action.UnlinkAndShowInfoAsync(asking) : default;
}
