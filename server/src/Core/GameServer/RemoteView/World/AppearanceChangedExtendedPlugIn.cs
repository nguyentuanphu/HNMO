// <copyright file="AppearanceChangedExtendedPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.World;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView.Character;
using HNMO.Network.Packets.ServerToClient;

/// <summary>
/// Shows extended clients that a player wears something else.
/// </summary>
/// <param name="player">The player who sees it.</param>
[PlugIn]
[Display(Name = nameof(PlugInResources.AppearanceChangedExtendedPlugIn_Name), Description = nameof(PlugInResources.AppearanceChangedExtendedPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("A2F298E4-9F48-402A-B30D-9BC2BA8DEB2E")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class AppearanceChangedExtendedPlugIn(RemotePlayer player) : IAppearanceChangedPlugIn
{
    private const byte NoItem = 0xFF;

    /// <inheritdoc />
    public ValueTask AppearanceChangedAsync(Player changedPlayer, Item changedItem, byte itemSlot, bool isEquipped)
    {
        // Only the group tells that it was taken off. The rest still describes the item.
        var definition = changedItem.GetNeededDefinition();
        return player.Connection.SendAppearanceChangedExtendedAsync(
            changedPlayer.GetId(player),
            itemSlot,
            isEquipped ? definition.Group : NoItem,
            (ushort)definition.Number,
            changedItem.Level,
            (byte)(ItemSerializerHelper.GetExcellentByte(changedItem) | ItemSerializerHelper.GetFenrirByte(changedItem)),
            (byte)(changedItem.FindAncientSet()?.AncientSetDiscriminator ?? 0),
            changedPlayer.SelectedCharacter is { } character && new CharacterAppearanceDataAdapter(character).FullAncientSetEquipped);
    }
}
