// <copyright file="ShowCharacterListPlugIn095.cs" company="HNMO">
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

/// <summary>Shows the characters of an account to the clients of the classic versions.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowCharacterListPlugIn095_Name), Description = nameof(PlugInResources.ShowCharacterListPlugIn095_Description), ResourceType = typeof(PlugInResources))]
[Guid("004E97F5-5817-45F5-BB0E-D4F78007768C")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class ShowCharacterListPlugIn095(RemotePlayer player) : IShowCharacterListPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowCharacterListAsync()
    {
        if (player.Account is not { } account)
        {
            return;
        }

        Character[] characters = [.. account.Characters.OrderBy(x => x.CharacterSlot)];
        await player.Connection.SendPacketAsync(CharacterList095Ref.GetRequiredSize(characters.Length), Write).ConfigureAwait(false);

        void Write(Span<byte> data)
        {
            var packet = new CharacterList095Ref(data) { CharacterCount = (byte)characters.Length };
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
