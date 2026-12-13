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

    /// <summary>
    /// Finds the tag of a bound item by its serial, e.g. a source serial kept in a reward that is delivered later.
    /// A tag that the host unbound meanwhile, or whose auto-unbind days are over, doesn't count.
    /// </summary>
    /// <param name="serial">The serial of the bound source.</param>
    /// <returns>The tag if that serial is still bound; otherwise <see langword="null"/>.</returns>
    public static GiftItemTag? FindBound(Guid? serial)
        => GiftItemRegistry.IsBound(serial) ? GiftItemRegistry.GetTag(serial) : null;

    /// <summary>Returns the newer (later auto-unbind) of two bound tags.</summary>
    /// <param name="first">The first tag.</param>
    /// <param name="second">The second tag.</param>
    /// <returns>The tag with the later gift time, or the one that is not <see langword="null"/>.</returns>
    public static GiftItemTag? Newest(GiftItemTag? first, GiftItemTag? second)
        => first is null ? second : second is null ? first : (second.CreatedAtUtc > first.CreatedAtUtc ? second : first);

    /// <summary>
    /// Gets the key of a bound marker that stands for bound items handed in over several requests before a reward is
    /// given (e.g. 10 Renas registered one by one). The marker is an ordinary tag in the registry, so it is saved
    /// like any item tag and survives a restart.
    /// </summary>
    /// <param name="scope">What the items are handed in for, e.g. <c>NpcRegistration:RegisteredRenas</c>.</param>
    /// <param name="ownerId">The character (or account) that hands them in.</param>
    /// <returns>A stable key for this owner and scope.</returns>
    public static Guid PendingKey(string scope, Guid ownerId)
    {
        var hash = System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes($"hnmo-bound-pending:{scope}:{ownerId:N}"));
        return new Guid(hash);
    }

    /// <summary>Remembers that a bound item went into the pending marker <paramref name="key"/>.</summary>
    /// <param name="key">The marker key from <see cref="PendingKey"/>.</param>
    /// <param name="source">The tag of the bound item handed in, or <see langword="null"/> when it was not bound.</param>
    /// <param name="channel">Where it was handed in.</param>
    public static void AddPending(Guid key, GiftItemTag? source, string channel)
    {
        if (source is null)
        {
            return;
        }

        var existing = FindBound(key);
        if (existing is not null && existing.CreatedAtUtc >= source.CreatedAtUtc)
        {
            return;
        }

        GiftItemRegistry.Register(new GiftItemTag(
            key,
            IsGift: true,
            IsBound: true,
            GiftId: source.GiftId,
            Source: channel,
            GrantedBy: source.GrantedBy,
            Reason: $"Bound item {source.Serial:N} handed in",
            CreatedAtUtc: source.CreatedAtUtc));
    }

    /// <summary>
    /// Saves a copy of <paramref name="source"/> under a serial of its own, for a reward that is delivered later from a
    /// source that may change meanwhile (a pending marker that is cleared when the reward is made).
    /// </summary>
    /// <param name="source">The bound tag, or <see langword="null"/>.</param>
    /// <param name="channel">What the reward is for.</param>
    /// <returns>The copy, or <see langword="null"/> when <paramref name="source"/> is <see langword="null"/>.</returns>
    public static GiftItemTag? Keep(GiftItemTag? source, string channel)
    {
        if (source is null)
        {
            return null;
        }

        var copy = source with { Serial = Guid.NewGuid(), Source = channel, Reason = $"Reward source of bound item {source.Serial:N}" };
        GiftItemRegistry.Register(copy);
        return copy;
    }

    /// <summary>Takes the pending marker when the reward is given: returns its tag and clears it.</summary>
    /// <param name="key">The marker key from <see cref="PendingKey"/>.</param>
    /// <returns>The tag to bind the reward with, or <see langword="null"/> when no bound item was handed in.</returns>
    public static GiftItemTag? TakePending(Guid key)
    {
        var tag = FindBound(key);
        if (tag is not null)
        {
            GiftItemRegistry.Register(tag with
            {
                IsBound = false,
                UnboundBy = "reward-given",
                UnboundReason = "The reward of the handed-in items was given and bound",
                UnboundAtUtc = GiftItemRegistry.UtcNow(),
            });
        }

        return tag;
    }

    /// <summary>Binds every result item when a bound ingredient went into the mix.</summary>
    /// <param name="source">The tag of the bound ingredient, from <see cref="FindBound(IEnumerable{Item})"/>.</param>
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
