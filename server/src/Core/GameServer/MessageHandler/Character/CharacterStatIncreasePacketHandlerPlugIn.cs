// <copyright file="CharacterStatIncreasePacketHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameServer.Properties;
using HNMO.GameServer.RemoteView;
using HNMO.Network.Packets.ClientToServer;

/// <summary>Adds a point to a stat.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.CharacterStatIncreasePacketHandlerPlugIn_Name), Description = nameof(PlugInResources.CharacterStatIncreasePacketHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5DC06689-B2DD-4CA2-8F93-97FB1198BA70")]
[BelongsToGroup(CharacterGroupHandlerPlugIn.GroupKey)]
public class CharacterStatIncreasePacketHandlerPlugIn : PlayerPacketHandler, ISubPacketHandlerPlugIn
{
    private readonly IncreaseStatsAction _action = new();

    /// <inheritdoc />
    public override byte Key => IncreaseCharacterStatPoint.SubCode;

    /// <inheritdoc />
    protected override int MinimumLength => IncreaseCharacterStatPoint.Length;

    /// <inheritdoc />
    protected override ValueTask HandleAsync(Player player, Memory<byte> packet)
        => ((IncreaseCharacterStatPoint)packet).StatType.TryGetAttributeDefinition(out var attribute)
            ? this._action.IncreaseStatsAsync(player, attribute)
            : default;
}
