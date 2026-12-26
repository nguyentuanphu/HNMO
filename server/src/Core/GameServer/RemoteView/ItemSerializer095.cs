// <copyright file="ItemSerializer095.cs" company="HNMO">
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

/// <summary>Writes items for clients since version 0.95, also for the ones of the classic realm.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemSerializer095_Name), Description = nameof(PlugInResources.ItemSerializer095_Description), ResourceType = typeof(PlugInResources))]
[Guid("4BD85C02-C43E-494D-B6B8-767ED94E09F0")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class ItemSerializer095 : IItemSerializer
{
    /// <inheritdoc />
    public int NeededSpace => 4;

    /// <inheritdoc />
    public int SerializeItem(Span<byte> target, Item item)
    {
        var definition = item.GetNeededDefinition();
        var type = (definition.Group << 5) | (definition.Number & 0x1F);
        var optionLevel = item.GetNormalOption()?.Level ?? 0;
        target[0] = (byte)type;
        target[1] = ItemSerializerHelper.GetLevelByte(item, item.GetShownLevel(), optionLevel);
        target[2] = item.Durability();
        target[3] = (byte)((type > byte.MaxValue ? 0x80 : 0) | ((optionLevel & 0x04) << 4) | ItemSerializerHelper.GetBits(item, ItemOptionTypes.Excellent));
        return this.NeededSpace;
    }

    /// <inheritdoc />
    /// <exception cref="NotImplementedException">Always: this client never sends items.</exception>
    public Item DeserializeItem(Span<byte> source, GameConfiguration gameConfiguration, IContext persistenceContext) => throw new NotImplementedException();
}
