// <copyright file="BoundItemInheritance.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Items;

using HNMO.Interfaces;

/// <summary>
/// K3: an item made from a bound item is bound too, so a mix can't turn a bound gift into a tradable item.
/// </summary>
public static class BoundItemInheritance
{
    /// <summary>Finds the tag of the first bound item among <paramref name="consumed"/>.</summary>
    /// <param name="consumed">The items that go into a mix.</param>
    /// <returns>The tag of a bound ingredient, or <see langword="null"/> if none is bound.</returns>
    public static GiftItemTag? FindBound(IEnumerable<Item> consumed)
    {
        foreach (var item in consumed)
        {
            if (GiftItemRegistry.IsBound(item.Serial) && GiftItemRegistry.GetTag(item.Serial) is { } tag)
            {
                return tag;
            }
        }

        return null;
    }

    /// <summary>Binds every result item when a bound ingredient went into the mix.</summary>
    /// <param name="source">The tag of the bound ingredient, from <see cref="FindBound"/>.</param>
    /// <param name="results">The created or changed items.</param>
    /// <param name="channel">Where the items were made, e.g. <c>ChaosMix</c>.</param>
    /// <remarks>The results keep the gift time of the ingredient, so the auto-unbind days count from the gift.</remarks>
    public static void BindResults(GiftItemTag? source, IEnumerable<Item> results, string channel)
    {
        if (source is null)
        {
            return;
        }

        foreach (var item in results)
        {
            var serial = item.EnsureSerial();
            if (GiftItemRegistry.IsBound(serial))
            {
                continue;
            }

            GiftItemRegistry.Register(new GiftItemTag(
                serial,
                IsGift: true,
                IsBound: true,
                GiftId: source.GiftId,
                Source: channel,
                GrantedBy: source.GrantedBy,
                Reason: $"Made from bound item {source.Serial:N}",
                CreatedAtUtc: source.CreatedAtUtc));
        }
    }
}
