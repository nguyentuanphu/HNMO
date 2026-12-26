// <copyright file="AppearanceSerializer095.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.Properties;

/// <summary>Writes how characters look for clients since version 0.95, also for the ones of the classic realm.</summary>
/// <remarks>Unconfirmed: pets which the client doesn't know are written like none.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AppearanceSerializer095_Name), Description = nameof(PlugInResources.AppearanceSerializer095_Description), ResourceType = typeof(PlugInResources))]
[Guid("99616318-38BC-4C0A-A818-29D821B78DE2")]
[MinimumClient(0, 95, ClientLanguage.Invariant)]
public class AppearanceSerializer095 : AppearanceSerializerBase
{
    private static readonly AppearanceCache SharedCache = new();

    /// <inheritdoc />
    public override int NeededSpace => 11;

    /// <inheritdoc />
    private protected override AppearanceCache Cache => SharedCache;

    /// <inheritdoc />
    private protected override bool IsKnown(int number) => number < 32;

    /// <inheritdoc />
    private protected override void Write(Span<byte> target, IAppearanceData appearance, ItemAppearance?[] items)
    {
        WriteClass(ref target[0], appearance);
        target[1] = GetHand(items[0]);
        target[2] = GetHand(items[1]);
        target[3] = (byte)((GetArmor(items[2]) << 4) | GetArmor(items[3]));
        target[4] = (byte)((GetArmor(items[4]) << 4) | GetArmor(items[5]));
        var pet = items[Pet]?.Definition!.Number;
        target[5] = (byte)((GetArmor(items[6]) << 4) | (((items[Wings]?.Definition!.Number ?? 3) & 0x03) << 2) | (pet is { } number and < 3 ? number : 3));
        WriteGlow(target[6..], items);
        for (var slot = Helm; slot < AfterBoots; slot++)
        {
            if (items[slot] is not { } item || (item.Definition!.Number & 0x10) != 0)
            {
                target[9] |= (byte)GetArmorBit(slot);
            }

            if (Has(items[slot], ItemOptionTypes.Excellent))
            {
                target[10] |= (byte)GetArmorBit(slot);
            }
        }

        if (pet == 3)
        {
            target[9] |= 0x04;
        }
    }

    private static byte GetHand(ItemAppearance? item) => item?.Definition is { } definition ? (byte)((definition.Group << 5) | (definition.Number & 0x1F)) : (byte)0xFF;

    private static int GetArmor(ItemAppearance? item) => (item?.Definition!.Number ?? 0x0F) & 0x0F;
}
