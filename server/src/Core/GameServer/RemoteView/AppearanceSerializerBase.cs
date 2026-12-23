// <copyright file="AppearanceSerializerBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>What the ways to write how a character looks have in common.</summary>
public abstract class AppearanceSerializerBase : IAppearanceSerializer
{
    /// <summary>The slot of the first armor part.</summary>
    private protected const int Helm = 2;

    /// <summary>The slot after the last armor part.</summary>
    private protected const int AfterBoots = 7;

    /// <summary>The slot of the wings.</summary>
    private protected const int Wings = 7;

    /// <summary>The slot of the pet.</summary>
    private protected const int Pet = 8;

    private const int SlotCount = 9;

    /// <inheritdoc />
    public abstract int NeededSpace { get; }

    /// <summary>Gets the kept bytes. All serializers of the same kind share them.</summary>
    private protected abstract AppearanceCache Cache { get; }

    /// <inheritdoc />
    public void WriteAppearanceData(Span<byte> target, IAppearanceData appearance, bool useCache)
    {
        if (target.Length < this.NeededSpace)
        {
            throw new ArgumentException($"{this.NeededSpace} bytes are needed.", nameof(target));
        }

        target = target[..this.NeededSpace];
        if (useCache)
        {
            this.Cache.Write(target, appearance, this.WriteNew);
        }
        else
        {
            this.WriteNew(target, appearance);
        }
    }

    /// <inheritdoc />
    public void InvalidateCache(IAppearanceData appearance) => this.Cache.Remove(appearance);

    /// <summary>Gets the glow of the hands and the armor, three bits for each.</summary>
    /// <param name="target">Where the three bytes are written.</param>
    /// <param name="items">The items by their slots.</param>
    private protected static void WriteGlow(Span<byte> target, ItemAppearance?[] items)
    {
        var glow = 0;
        for (var i = 0; i < AfterBoots; i++)
        {
            glow |= (items[i]?.GetGlowLevel() ?? 0) << (i * 3);
        }

        (target[0], target[1], target[2]) = ((byte)(glow >> 16), (byte)(glow >> 8), (byte)glow);
    }

    /// <summary>Writes the class and the pose into the first byte.</summary>
    /// <param name="target">The byte.</param>
    /// <param name="appearance">How the character looks.</param>
    private protected static void WriteClass(ref byte target, IAppearanceData appearance)
        => target = (byte)(((appearance.CharacterClass?.Number ?? 0) << 3) | (byte)appearance.Pose);

    /// <summary>Gets the bit of an armor part, in the bytes which have one for each from the highest on.</summary>
    /// <param name="slot">The slot.</param>
    /// <returns>The bit.</returns>
    private protected static int GetArmorBit(int slot) => 0x80 >> (slot - Helm);

    /// <summary>Determines whether an item has an option which others can see.</summary>
    /// <param name="item">The item.</param>
    /// <param name="type">The type of the option.</param>
    /// <returns><c>true</c> if it has.</returns>
    private protected static bool Has(ItemAppearance? item, ItemOptionType type) => item?.VisibleOptions.Any(x => x == type) is true;

    /// <summary>Determines whether the client can show an item.</summary>
    /// <param name="number">The number of the item in its group.</param>
    /// <returns><c>true</c> if it can. Else it's written like an empty slot.</returns>
    private protected virtual bool IsKnown(int number) => true;

    /// <summary>Writes how a character looks.</summary>
    /// <param name="target">Where it's written. All bytes are 0.</param>
    /// <param name="appearance">How the character looks.</param>
    /// <param name="items">The items by their slots. All have a definition.</param>
    private protected abstract void Write(Span<byte> target, IAppearanceData appearance, ItemAppearance?[] items);

    private void WriteNew(Span<byte> target, IAppearanceData appearance)
    {
        var items = new ItemAppearance?[SlotCount];
        foreach (var item in appearance.EquippedItems)
        {
            if (item.ItemSlot < SlotCount && item.Definition is { } definition && this.IsKnown(definition.Number))
            {
                items[item.ItemSlot] ??= item;
            }
        }

        target.Clear();
        this.Write(target, appearance, items);
    }
}
