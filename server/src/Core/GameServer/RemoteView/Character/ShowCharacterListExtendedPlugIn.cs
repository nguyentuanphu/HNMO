// <copyright file="ShowCharacterListExtendedPlugIn.cs" company="HNMO">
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

/// <summary>Shows the characters of an account to extended clients.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.ShowCharacterListExtendedPlugIn_Name), Description = nameof(PlugInResources.ShowCharacterListExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("DDDEED0A-9421-4A9B-9ED8-0691B7051666")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class ShowCharacterListExtendedPlugIn(RemotePlayer player) : IShowCharacterListPlugIn
{
    /// <inheritdoc />
    public async ValueTask ShowCharacterListAsync()
    {
        if (player.Account is not { } account)
        {
            return;
        }

        Character[] characters = [.. account.Characters.OrderBy(x => x.CharacterSlot)];
        var unlocked = player.GetUnlockedClasses();
        var positions = new GuildMemberRole[characters.Length];
        for (var i = 0; i < positions.Length; i++)
        {
            positions[i] = (await player.GameServerContext.GuildServer.GetGuildPositionAsync(characters[i].Id).ConfigureAwait(false)).ToMemberRole();
        }

        await player.Connection.SendCharacterClassCreationUnlockAsync(unlocked).ConfigureAwait(false);
        await player.Connection.SendPacketAsync(CharacterListExtendedRef.GetRequiredSize(characters.Length), Write).ConfigureAwait(false);

        void Write(Span<byte> data)
        {
            var packet = new CharacterListExtendedRef(data)
            {
                UnlockFlags = unlocked,
                CharacterCount = (byte)characters.Length,
                IsVaultExtended = account.IsVaultExtended,
            };
            for (var i = 0; i < characters.Length; i++)
            {
                var character = characters[i];
                var entry = packet[i];
                entry.SlotIndex = character.CharacterSlot;
                entry.Name = character.Name;
                entry.Level = character.GetLevel();
                entry.Status = character.CharacterStatus.Convert();
                entry.GuildPosition = positions[i];
                player.AppearanceSerializer.WriteAppearanceData(entry.Appearance, new CharacterAppearanceDataAdapter(character), false);
            }
        }
    }
}
