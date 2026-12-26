// <copyright file="DiscordIntegrationInfoRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Discord;
using HNMO.GameServer.Properties;

/// <summary>Handles the question of a client how it stands about Discord.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.DiscordIntegrationInfoRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.DiscordIntegrationInfoRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("956C19CC-95CD-4EC0-8E38-63D62B47B127")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class DiscordIntegrationInfoRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private readonly DiscordIntegrationAction _action = new();

    /// <inheritdoc />
    public byte Key => 0x02;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public ValueTask HandlePacketAsync(object player, Memory<byte> packet)
        => player is Player { SelectedCharacter: not null } asking ? this._action.ShowIntegrationInfoAsync(asking) : default;
}
