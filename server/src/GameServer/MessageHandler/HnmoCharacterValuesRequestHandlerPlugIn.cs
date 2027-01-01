// <copyright file="HnmoCharacterValuesRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.GameLogic;
using HNMO.GameLogic.Views.Character;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Network.PlugIns;
using HNMO.PlugIns;

/// <summary>Handles <see cref="HnmoCharacterValuesRequest"/> (<c>F5 78</c>): the values of the character window.</summary>
[PlugIn]
[Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.HnmoCharacterValuesRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoCharacterValuesRequestHandlerPlugIn_Description))]
[Guid("5F0B93A8-72CE-4D16-8E4B-D93A60C7F125")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
internal sealed class HnmoCharacterValuesRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public byte Key => HnmoCharacterValuesRequest.SubCode;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(Player player, Memory<byte> packet)
    {
        if (player.SelectedCharacter is null || player.Attributes is not { } attributes)
        {
            return;
        }

        var kills = HNMO.GameLogic.PlugIns.MonsterKills.MonsterKillCounterPlugIn.GetSnapshot(player)?.Total ?? -1;
        var values = CharacterValues.Of(attributes) with { MonsterKills = kills };
        await player.InvokeViewPlugInAsync<IHnmoCharacterValuesViewPlugIn>(p => p.ShowCharacterValuesAsync(values)).ConfigureAwait(false);
    }
}
