// <copyright file="AppearanceSerializerExtended.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.Properties;

/// <summary>Writes how characters look for the extended clients.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AppearanceSerializerExtended_Name), Description = nameof(PlugInResources.AppearanceSerializerExtended_Description), ResourceType = typeof(PlugInResources))]
[Guid("A17EDFF7-236B-4EC9-899A-A6FC8BBA840C")]
[MinimumClient(106, 3, ClientLanguage.Invariant)]
public class AppearanceSerializerExtended : AppearanceSerializerBase
{
    private static readonly AppearanceCache SharedCache = new();

    /// <inheritdoc />
    public override int NeededSpace => 27;

    /// <inheritdoc />
    private protected override AppearanceCache Cache => SharedCache;

    /// <inheritdoc />
    private protected override void Write(Span<byte> target, IAppearanceData appearance, ItemAppearance?[] items)
    {
        target[0] = (byte)(appearance.CharacterClass?.Number ?? 0);
        target[1] = (byte)((byte)appearance.Pose
            | (appearance.FullAncientSetEquipped ? 0x10 : 0)
            | (appearance.CharacterStatus == CharacterStatus.GameMaster ? 0x20 : 0));
        for (var slot = 0; slot < AfterBoots; slot++)
        {
            var part = target.Slice(2 + (slot * 3), 3);
            WriteItem(part, items[slot]);
            if (items[slot] is { } item)
            {
                part[2] = (byte)((item.GetGlowLevel() << 4)
                    | (Has(item, ItemOptionTypes.Excellent) ? 0x08 : 0)
                    | (Has(item, ItemOptionTypes.AncientOption) ? 0x04 : 0));
            }
        }

        WriteItem(target.Slice(23, 2), items[Wings]);
        WriteItem(target.Slice(25, 2), items[Pet]);
        if (items[Pet] is { } pet)
        {
            target[25] |= Has(pet, ItemOptionTypes.BlackFenrir) ? (byte)0x02
                : Has(pet, ItemOptionTypes.BlueFenrir) ? (byte)0x04
                : Has(pet, ItemOptionTypes.GoldFenrir) ? (byte)0x06
                : (byte)0;
        }
    }

    private static void WriteItem(Span<byte> target, ItemAppearance? item)
        => (target[0], target[1]) = item?.Definition is { } definition
            ? ((byte)((definition.Group << 4) | ((definition.Number >> 8) & 0x0F)), (byte)definition.Number)
            : ((byte)0xFF, (byte)0xFF);
}
