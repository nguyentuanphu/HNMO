// <copyright file="EnterOnWerewolfHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Asks the werewolf to bring the player into the barracks.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EnterOnWerewolfHandlerPlugIn_Name), Description = nameof(PlugInResources.EnterOnWerewolfHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3ECA37DE-2D8E-4617-8A44-B1A616B7C74C")]
[MinimumClient(3, 0, ClientLanguage.Invariant)]
[BelongsToGroup(NpcActionGroupHandlerPlugIn.GroupKey)]
public class EnterOnWerewolfHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly EnterBarracksOfBalgassAction _action = new();

    /// <inheritdoc />
    public override byte Key => EnterOnWerewolfRequest.SubCode;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet) => this._action.TryEnterQuestMapAsync(player);
}
