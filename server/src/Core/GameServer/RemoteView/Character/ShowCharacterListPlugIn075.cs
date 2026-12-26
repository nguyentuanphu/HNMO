// <copyright file="ShowCharacterListPlugIn075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views.Character;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ServerToClient;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Shows the characters of an account to the oldest clients.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowCharacterListPlugIn075_Name), Description = nameof(PlugInResources.ShowCharacterListPlugIn075_Description), ResourceType = typeof(PlugInResources))]
[Guid("650A3478-729E-4995-ADAF-BDEB829A92E5")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class ShowCharacterListPlugIn075(RemotePlayer player) : IShowCharacterListPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowCharacterListAsync()
    {
        if (player.Account is not { } account)
        {
            return;
        }

        Character[] characters = [.. account.Characters.OrderBy(x => x.CharacterSlot)];
        await player.Connection.SendPacketAsync(CharacterList075Ref.GetRequiredSize(characters.Length), Write).ConfigureAwait(false);

        void Write(Span<byte> data)
        {
            var packet = new CharacterList075Ref(data) { CharacterCount = (byte)characters.Length };
            for (var i = 0; i < characters.Length; i++)
            {
                var character = characters[i];
                var entry = packet[i];
                entry.SlotIndex = character.CharacterSlot;
                entry.Name = character.Name;
                entry.Level = character.GetLevel();
                entry.Status = character.CharacterStatus.Convert();
                player.AppearanceSerializer.WriteAppearanceData(entry.Appearance, new CharacterAppearanceDataAdapter(character), false);
            }
        }
    }
}
