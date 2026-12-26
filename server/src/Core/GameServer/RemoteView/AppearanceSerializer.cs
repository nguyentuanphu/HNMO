// <copyright file="AppearanceSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.Properties;

/// <summary>Writes how characters look for the clients of season 6.</summary>
/// <remarks>
/// Unconfirmed: the specification names the wings of each kind and the range of their index, but not which index belongs to which wings.
/// They count here in the order of the specification. Wings which the client doesn't know are written like none.
/// </remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AppearanceSerializer_Name), Description = nameof(PlugInResources.AppearanceSerializer_Description), ResourceType = typeof(PlugInResources))]
[Guid("54847CAF-7827-48FB-BF53-AF458A694FAF")]
[MinimumClient(5, 0, ClientLanguage.Invariant)]
public class AppearanceSerializer : AppearanceSerializerBase
{
    private static readonly AppearanceCache SharedCache = new();

    /// <inheritdoc />
    public override int NeededSpace => 18;

    /// <inheritdoc />
    private protected override AppearanceCache Cache => SharedCache;

    /// <inheritdoc />
    private protected override void Write(Span<byte> target, IAppearanceData appearance, ItemAppearance?[] items)
    {
        WriteClass(ref target[0], appearance);
        (target[1], target[12]) = GetHand(items[0]);
        (target[2], target[13]) = GetHand(items[1]);
        for (var slot = Helm; slot < AfterBoots; slot++)
        {
            WriteArmor(target, slot, items[slot]);
        }

        WriteGlow(target[6..], items);
        if (appearance.FullAncientSetEquipped)
        {
            target[11] |= 0x01;
        }

        WriteWings(target, items[Wings]?.Definition!.Number);
        WritePet(target, items[Pet]);
    }

    private static (byte Number, byte Group) GetHand(ItemAppearance? item)
        => item?.Definition is { } definition ? ((byte)definition.Number, (byte)(definition.Group << 5)) : ((byte)0xFF, (byte)0xF0);

    private static void WriteArmor(Span<byte> target, int slot, ItemAppearance? item)
    {
        // The nibbles of the five parts follow each other, once from the fourth byte on, and once from the lower half of the 14th byte on.
        var index = slot - Helm;
        var number = item?.Definition!.Number ?? 0x1FF;
        target[3 + (index / 2)] |= (byte)((number & 0x0F) << (index % 2 == 0 ? 4 : 0));
        target[13 + ((index + 1) / 2)] |= (byte)(((number / 32) & 0x0F) << (index % 2 == 0 ? 0 : 4));
        var bit = (byte)GetArmorBit(slot);
        target[9] |= (number & 0x10) != 0 ? bit : (byte)0;
        target[10] |= Has(item, ItemOptionTypes.Excellent) ? bit : (byte)0;
        target[11] |= Has(item, ItemOptionTypes.AncientOption) ? bit : (byte)0;
    }

    private static void WriteWings(Span<byte> target, short? number)
    {
        ReadOnlySpan<short> first = [0, 1, 2, 41];
        ReadOnlySpan<short> second = [3, 4, 5, 6, 30, 42, 49];
        ReadOnlySpan<short> third = [36, 37, 38, 39, 40, 43, 50];
        if (number is not { } wings)
        {
            return;
        }

        if (wings is >= 130 and <= 135)
        {
            target[5] |= 0x0C;
            target[17] |= (byte)((wings - 129) << 5);
            return;
        }

        var (kind, index) = first.Contains(wings) ? (0x04, first.IndexOf(wings))
            : second.Contains(wings) ? (0x08, second.IndexOf(wings))
            : third.Contains(wings) ? (0x0C, third.IndexOf(wings))
            : (0, -1);
        target[5] |= (byte)kind;
        target[9] |= (byte)(index + 1);
    }

    private static void WritePet(Span<byte> target, ItemAppearance? pet)
    {
        var number = pet?.Definition!.Number;
        target[5] |= number is { } small and < 3 ? (byte)small : (byte)3;
        switch (number)
        {
            case 3:
                target[10] |= 0x01;
                break;
            case 4:
                target[12] |= 0x01;
                break;
            case 37:
                target[12] |= 0x04;
                target[16] |= Has(pet, ItemOptionTypes.BlackFenrir) ? (byte)1 : Has(pet, ItemOptionTypes.BlueFenrir) ? (byte)2 : (byte)0;
                target[17] |= Has(pet, ItemOptionTypes.GoldFenrir) ? (byte)1 : (byte)0;
                break;
            case 64:
                target[16] |= 0x20;
                break;
            case 65:
                target[16] |= 0x40;
                break;
            case 66:
                target[16] |= 0x80;
                break;
            case 80:
                target[16] |= 0xE0;
                break;
            case 106:
                target[16] |= 0xA0;
                break;
            case 123:
                target[16] |= 0x60;
                break;
            default:
                // The client is told nothing more.
                break;
        }
    }
}
