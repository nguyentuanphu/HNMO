// <copyright file="K4Trace.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Reflection;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Reads the K4 trace of an item in tests (the registry's in-memory store).</summary>
internal static class K4Trace
{
    /// <summary>Waits for the queue and reads the origin of <paramref name="item"/>.</summary>
    /// <param name="item">The item.</param>
    /// <returns>The origin, or <see langword="null"/>.</returns>
    public static async Task<ItemOriginRecord?> OriginAsync(Item? item)
    {
        Assert.That(item?.Serial, Is.Not.Null, "the item got a serial");
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return await ItemTraceRegistry.GetOriginAsync(item!.Serial).ConfigureAwait(false);
    }

    /// <summary>Waits for the queue and tells how many records were queued since the last reset.</summary>
    /// <returns>The number of queued origins and moves.</returns>
    public static async Task<long> QueuedAsync()
    {
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return ItemTraceRegistry.EnqueuedCount;
    }

    /// <summary>Fills every free bag slot of <paramref name="player"/> with a 1x1 item.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The filler items.</returns>
    public static async Task<List<Item>> FillBagAsync(Player player)
    {
        var filler = new HNMO.Persistence.BasicModel.ItemDefinition { Group = 14, Number = 0, Name = "Filler", Width = 1, Height = 1, Durability = 1 };
        var items = new List<Item>();
        for (var slot = HNMO.DataModel.InventoryConstants.EquippableSlotsCount; slot < HNMO.DataModel.InventoryConstants.EquippableSlotsCount + 64; slot++)
        {
            if (player.Inventory!.GetItem((byte)slot) is not null)
            {
                continue;
            }

            var item = player.PersistenceContext.CreateNew<Item>();
            item.Definition = filler;
            item.Durability = 1;
            await player.Inventory.AddItemAsync((byte)slot, item).ConfigureAwait(false);
            items.Add(item);
        }

        return items;
    }

    /// <summary>Waits for the queue and reads the move kinds of <paramref name="serial"/>.</summary>
    /// <param name="serial">The serial.</param>
    /// <returns>The move kinds, oldest first.</returns>
    public static async Task<IReadOnlyList<string>> MovesAsync(Guid serial)
    {
        await ItemTraceRegistry.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        return (await ItemTraceRegistry.GetTimelineAsync(serial).ConfigureAwait(false)).Select(m => m.EventKind).ToList();
    }

    /// <summary>A player persistence context whose save answers "not saved" (no exception) while <c>fails</c> says so.</summary>
    public class SaveNotDoneContext : DispatchProxy
    {
        private IPlayerContext _inner = null!;

        private Func<bool> _fails = null!;

        /// <summary>Replaces the persistence context of <paramref name="player"/>.</summary>
        /// <param name="player">The player.</param>
        /// <param name="fails">Whether a save is not done.</param>
        public static void Install(Player player, Func<bool> fails)
        {
            var proxy = Create<IPlayerContext, SaveNotDoneContext>();
            var context = (SaveNotDoneContext)(object)proxy;
            context._inner = player.PersistenceContext;
            context._fails = fails;
            typeof(Player).GetField($"<{nameof(Player.PersistenceContext)}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(player, proxy);
        }

        /// <inheritdoc />
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IContext.SaveChangesAsync) && this._fails())
            {
                return ValueTask.FromResult(false);
            }

            try
            {
                return targetMethod.Invoke(this._inner, args);
            }
            catch (TargetInvocationException ex) when (ex.InnerException is { } inner)
            {
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner);
                throw;
            }
        }
    }
}
