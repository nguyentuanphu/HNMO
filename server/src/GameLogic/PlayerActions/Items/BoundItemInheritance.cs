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
    /// <summary>
    /// Finds the tag of the newest bound gift among <paramref name="consumed"/>. The newest, so mixing a fresh gift
    /// with an old one doesn't make the result unbind on the old gift's date.
    /// </summary>
    /// <param name="consumed">The items that go into a mix.</param>
    /// <returns>The tag of a bound ingredient, or <see langword="null"/> if none is bound.</returns>
    public static GiftItemTag? FindBound(IEnumerable<Item> consumed)
    {
        GiftItemTag? newest = null;
        foreach (var item in consumed)
        {
            if (GiftItemRegistry.IsBound(item.Serial)
                && GiftItemRegistry.GetTag(item.Serial) is { } tag
                && (newest is null || tag.CreatedAtUtc > newest.CreatedAtUtc))
            {
                newest = tag;
            }
        }

        return newest;
    }

    /// <summary>Binds every result item when a bound ingredient went into the mix.</summary>
    /// <param name="source">The tag of the bound ingredient, from <see cref="FindBound"/>.</param>
    /// <param name="results">The created or changed items.</param>
    /// <param name="channel">Where the items were made, e.g. <c>ChaosMix</c>.</param>
    /// <remarks>
    /// The results keep the gift time of the ingredient, so the auto-unbind days count from the gift. A result that is
    /// already bound with an older gift time (a newer bound stack merged into an older one) takes the newer time.
    /// </remarks>
    public static void BindResults(GiftItemTag? source, IEnumerable<Item> results, string channel)
    {
        if (source is null)
        {
            return;
        }

        foreach (var item in results)
        {
            var serial = item.EnsureSerial();
            ItemTraceRegistry.MarkAdminMade(serial); // K4: a result of a gift item is traced like the gift.
            if (GiftItemRegistry.IsBound(serial) && GiftItemRegistry.GetTag(serial) is { } existing)
            {
                if (existing.CreatedAtUtc < source.CreatedAtUtc)
                {
                    GiftItemRegistry.Register(existing with { CreatedAtUtc = source.CreatedAtUtc });
                }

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
