// <copyright file="ImperialGuardianEnterRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.MiniGames;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks for entering the fortress of the Imperial Guardian, while the player talks to its NPC.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ImperialGuardianEnterRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.ImperialGuardianEnterRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C83F2A6D-91E4-4B57-A0D6-2E7B5F48C913")]
[BelongsToGroup(ImperialGuardianGroupHandlerPlugIn.GroupKey)]
public class ImperialGuardianEnterRequestHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly EnterImperialGuardianAction _action = new();

    /// <inheritdoc />
    public override byte Key => EnterEmpireGuardianEvent.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => EnterEmpireGuardianEvent.Length;

    /// <inheritdoc />
    /// <remarks>The server finds the ticket itself, so its slot in the packet has no meaning.</remarks>
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.TryEnterAsync(player);
}
