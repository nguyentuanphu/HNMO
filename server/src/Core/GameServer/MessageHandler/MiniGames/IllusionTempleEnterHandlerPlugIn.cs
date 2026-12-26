// <copyright file="IllusionTempleEnterHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameServer.MessageHandler.MuHelper;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;
using MiniGameType = HNMO.DataModel.Configuration.MiniGameType;

/// <summary>Asks for entering the illusion temple. The client names the level or the map.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.IllusionTempleEnterHandlerPlugIn_Name), Description = nameof(PlugInResources.IllusionTempleEnterHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("D4F0076F-86D2-4712-B9FD-6B1C58B11969")]
[BelongsToGroup(MuHelperGroupHandler.GroupKey)]
public class IllusionTempleEnterHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly EnterMiniGameAction _action = new();

    /// <inheritdoc />
    public override byte Key => IllusionTempleEnterRequest.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => IllusionTempleEnterRequest.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        IllusionTempleEnterRequest message = packet;
        var number = message.MapNumber;
        var ticketSlot = message.ItemSlot - InventoryConstants.EquippableSlotsCount;
        if (ticketSlot < 0 || player.SelectedCharacter?.CharacterClass is null)
        {
            return default;
        }

        var temples = player.GameContext.Configuration.MiniGameDefinitions.Where(x => x.Type == MiniGameType.IllusionTemple).ToList();
        var temple = temples.Find(x => x.GameLevel == number) ?? temples.Find(x => x.Entrance?.Map?.Number == number);
        return this._action.TryEnterMiniGameAsync(player, MiniGameType.IllusionTemple, temple?.GameLevel ?? number, (byte)ticketSlot);
    }
}
