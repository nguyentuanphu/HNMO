// <copyright file="AppearanceSerializer075.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameServer.Properties;

/// <summary>Writes how characters look for clients of version 0.75.</summary>
/// <remarks>Unconfirmed: items with numbers of 16 and more are written like empty slots.</remarks>
[PlugIn]
[Display(Name = nameof(PlugInResources.AppearanceSerializer075_Name), Description = nameof(PlugInResources.AppearanceSerializer075_Description), ResourceType = typeof(PlugInResources))]
[Guid("D20EEBFA-12C1-4A86-B202-63121EB2A95B")]
[MinimumClient(0, 75, ClientLanguage.Invariant)]
public class AppearanceSerializer075 : AppearanceSerializerBase
{
    private static readonly AppearanceCache SharedCache = new();

    /// <inheritdoc />
    public override int NeededSpace => 9;

    /// <inheritdoc />
    private protected override AppearanceCache Cache => SharedCache;

    /// <inheritdoc />
    private protected override bool IsKnown(int number) => number < 16;

    /// <inheritdoc />
    private protected override void Write(Span<byte> target, IAppearanceData appearance, ItemAppearance?[] items)
    {
        WriteClass(ref target[0], appearance);
        target[1] = GetHand(items[0]);
        target[2] = GetHand(items[1]);
        target[3] = (byte)((GetArmor(items[2]) << 4) | GetArmor(items[3]));
        target[4] = (byte)((GetArmor(items[4]) << 4) | GetArmor(items[5]));
        target[5] = (byte)((GetArmor(items[6]) << 4) | (GetSmall(items[Wings]) << 2) | GetSmall(items[Pet]));
        WriteGlow(target[6..], items);
    }

    private static byte GetHand(ItemAppearance? item) => item?.Definition is { } definition ? (byte)((definition.Group << 4) | (definition.Number & 0x0F)) : (byte)0xFF;

    // The sets of the elves begin at 10. For the client they are the ones which begin at 0.
    private static int GetArmor(ItemAppearance? item) => item?.Definition?.Number is { } number ? (number >= 10 ? number - 10 : number) : 0x0F;

    private static int GetSmall(ItemAppearance? item) => item?.Definition?.Number is { } number and < 3 ? number : 3;
}
