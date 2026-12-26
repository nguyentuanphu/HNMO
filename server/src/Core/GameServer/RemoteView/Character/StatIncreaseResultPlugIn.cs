// <copyright file="StatIncreaseResultPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView.Character;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.Inventory;
using HNMO.GameLogic.Views.World;
using HNMO.GameServer.Properties;
using HNMO.Network.Packets;
using HNMO.Network.Packets.ServerToClient;

/// <summary>Shows that points were added to a stat.</summary>
/// <param name="player">The player.</param>
/// <remarks>The packet has no number of points. If it was more than one, the client gets the whole character anew, and the player comes to the own place again.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.StatIncreaseResultPlugIn_Name), Description = nameof(PlugInResources.StatIncreaseResultPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("CE603B3C-CF25-426F-9CB9-5CC367843DE8")]
public class StatIncreaseResultPlugIn(RemotePlayer player) : IStatIncreaseResultPlugIn
{
    /// <inheritdoc />
    public async ValueTask StatIncreaseResultAsync(AttributeDefinition statType, ushort addedPoints)
    {
        if (player.Attributes is not { } attributes)
        {
            return;
        }

        if (addedPoints > 1)
        {
            await player.InvokeViewPlugInAsync<IObjectsOutOfScopePlugIn>(x => x.ObjectsOutOfScopeAsync([player])).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateCharacterStatsPlugIn>(x => x.UpdateCharacterStatsAsync()).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<IUpdateInventoryListPlugIn>(x => x.UpdateInventoryListAsync()).ConfigureAwait(false);
            if (player.CurrentMap?.Definition is { } map)
            {
                var place = player.Position;
                await player.WarpToAsync(new() { Map = map, X1 = place.X, Y1 = place.Y, X2 = place.X, Y2 = place.Y, Direction = player.Rotation }).ConfigureAwait(false);
            }

            return;
        }

        var type = statType.GetCharacterStatAttribute();
        var dependent = type switch
        {
            CharacterStatAttribute.Vitality => attributes.GetShort(Stats.MaximumHealth),
            CharacterStatAttribute.Energy => attributes.GetShort(Stats.MaximumMana),
            _ => (ushort)0,
        };
        await player.Connection.SendCharacterStatIncreaseResponseAsync(addedPoints > 0, type, dependent, attributes.GetShort(Stats.MaximumShield), attributes.GetShort(Stats.MaximumAbility)).ConfigureAwait(false);
    }
}
