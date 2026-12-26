// <copyright file="DiscordLinkCodeRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Discord;
using HNMO.GameServer.Properties;

/// <summary>Handles the request for a code which links the account with a user of Discord.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DiscordLinkCodeRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DiscordLinkCodeRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5D383E4B-82FC-448A-8AAB-B38682150657")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class DiscordLinkCodeRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly DiscordIntegrationAction _action = new();

    /// <inheritdoc />
    public byte Key => 0x04;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        => player is Player { SelectedCharacter: not null } asking ? this._action.RequestLinkCodeAsync(asking) : default;
}
