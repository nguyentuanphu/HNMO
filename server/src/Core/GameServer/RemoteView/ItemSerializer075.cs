// <copyright file="ItemSerializer075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.Properties;
using HNMO.Persistence;

/// <summary>Writes items for clients of version 0.75.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemSerializer075_Name), Description = nameof(PlugInResources.ItemSerializer075_Description), ResourceType = typeof(PlugInResources))]
[Guid("A97F30CF-A189-43A2-9271-D3E5A24CC3FD")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class ItemSerializer075 : IItemSerializer
{
    /// <inheritdoc />
    public int NeededSpace => 3;

    /// <inheritdoc />
    public int SerializeItem(Span<byte> target, Item item)
    {
        var definition = item.GetNeededDefinition();
        target[0] = (byte)((definition.Group << 4) | (definition.Number & 0x0F));
        target[1] = ItemSerializerHelper.GetLevelByte(item, item.Level, item.Find(ItemOptionTypes.Option)?.Level ?? 0);
        target[2] = item.Durability();
        return this.NeededSpace;
    }

    /// <inheritdoc />
    /// <exception cref="NotImplementedException">Always: this client never sends items.</exception>
    public Item DeserializeItem(Span<byte> source, GameConfiguration gameConfiguration, IContext persistenceContext) => throw new NotImplementedException();
}
