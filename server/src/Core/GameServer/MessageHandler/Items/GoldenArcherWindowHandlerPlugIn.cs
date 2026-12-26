// <copyright file="GoldenArcherWindowHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Items;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items.ItemRegistration;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Registers an item at the NPC to which the player talks.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GoldenArcherWindowHandlerPlugIn_Name), Description = nameof(PlugInResources.GoldenArcherWindowHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F68AFB2B-CEE0-420E-89F2-30694045ED45")]
[MinimumClient(0, 90, ClientLanguage.Invariant)]
public class GoldenArcherWindowHandlerPlugIn : PlayerPacketHandler, IPacketHandlerPlugIn
{
    private readonly ItemRegistrationAction _action = new();

    /// <inheritdoc />
    public override byte Key => EventChipRegistrationRequest.Code;

    /// <inheritdoc />
    protected override async ValueTask HandleAsync(Player player, Memory<byte> packet)
    {
        if (player.OpenedNpc is { } npc && !await this._action.RegisterAsync(player).ConfigureAwait(false))
        {
            await player.InvokeViewPlugInAsync<IItemRegistrationResultPlugIn>(x => x.RegistrationResultAsync(npc.Definition.Number, ItemRegistrationOperation.MissingItem)).ConfigureAwait(false);
        }
    }
}
