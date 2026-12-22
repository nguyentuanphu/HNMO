// <copyright file="TestObserver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Map;

using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;
using HNMO.Pathfinding;
using IViewPlugIn = HNMO.Core.PlugIns.IViewPlugIn;

/// <summary>
/// Somebody on a map who writes down everything they are shown.
/// </summary>
internal sealed class TestObserver : ObservableObject, IBucketMapObserver, ILocateable, ISupportIdUpdate, ICustomPlugInContainer<IViewPlugIn>,
    INewNpcsInScopePlugIn, IObjectsOutOfScopePlugIn, IShowDroppedItemsPlugIn, IShowMoneyDropPlugIn, IDroppedItemsDisappearedPlugIn, IObjectMovedPlugIn,
    IShowHitPlugIn, IObjectGotKilledPlugIn, IActivateMagicEffectPlugIn, IDeactivateMagicEffectPlugIn
{
    private readonly Lock _lock = new();
    private readonly List<string> _log = [];

    public ushort Id { get; set; }

    public GameMap? CurrentMap { get; set; }

    public Point Position { get; set; }

    public int InfoRange { get; set; } = 12;

    public IList<Bucket<ILocateable>> ObservingBuckets { get; } = [];

    public ICustomPlugInContainer<IViewPlugIn> ViewPlugIns => this;

    /// <summary>Gets the objects which are shown now. Each may only appear once and disappear once.</summary>
    public HashSet<ushort> Visible { get; } = [];

    /// <summary>Gets what went wrong: something appeared twice or disappeared without having appeared.</summary>
    public List<string> Mistakes { get; } = [];

    /// <summary>Gets or sets something which happens before each view.</summary>
    public Func<ValueTask>? BeforeView { get; set; }

    /// <summary>Takes all lines which were written since the last call.</summary>
    /// <returns>The lines.</returns>
    public string[] TakeLog()
    {
        lock (this._lock)
        {
            string[] result = [.. this._log];
            this._log.Clear();
            return result;
        }
    }

    /// <inheritdoc />
    public T? GetPlugIn<T>()
        where T : class, IViewPlugIn => this as T;

    /// <inheritdoc />
    public ValueTask ActivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject)
        => this.WriteAsync($"effect {effect.Id} on {affectedObject.Id}", () => { });

    /// <inheritdoc />
    public ValueTask DeactivateMagicEffectAsync(MagicEffect effect, IAttackable affectedObject)
        => this.WriteAsync($"effect {effect.Id} off {affectedObject.Id}", () => { });

    /// <inheritdoc />
    public ValueTask ShowHitAsync(IAttackable target, HitInfo hitInfo)
    {
        var id = target.Id;
        return this.WriteAsync($"hit {id} {hitInfo.HealthDamage}", () => this.ExpectVisible(id, "was hit"));
    }

    /// <inheritdoc />
    public ValueTask ObjectGotKilledAsync(IAttackable killedObject, IAttacker? killerObject)
    {
        var id = killedObject.Id;
        return this.WriteAsync($"killed {id}{(killerObject is null ? string.Empty : $" by {killerObject.Id}")}", () => this.ExpectVisible(id, "died"));
    }

    /// <inheritdoc />
    public ValueTask NewNpcsInScopeAsync(IEnumerable<NonPlayerCharacter> newObjects, bool isSpawned = true)
        => this.AppearAsync("npc", newObjects.Select(x => x.Id), isSpawned);

    /// <inheritdoc />
    public ValueTask ShowDroppedItemsAsync(IEnumerable<DroppedItem> droppedItems, bool freshDrops)
        => this.AppearAsync("item", droppedItems.Select(x => x.Id), freshDrops);

    /// <inheritdoc />
    public ValueTask ShowMoneyAsync(ushort itemId, bool isFreshDrop, uint amount, Point point)
        => this.AppearAsync($"money {amount} at {point.X}/{point.Y}", [itemId], isFreshDrop);

    /// <inheritdoc />
    public ValueTask ObjectsOutOfScopeAsync(IEnumerable<IIdentifiable> objects) => this.DisappearAsync("out", objects.Select(x => x.Id));

    /// <inheritdoc />
    public ValueTask DroppedItemsDisappearedAsync(IEnumerable<ushort> disappearedItemIds) => this.DisappearAsync("gone", disappearedItemIds);

    /// <inheritdoc />
    public ValueTask ObjectMovedAsync(ILocateable movedObject, MoveType moveType)
    {
        var id = movedObject.Id;
        return this.WriteAsync($"moved {id} {moveType} {movedObject.Position.X}/{movedObject.Position.Y}", () =>
        {
            if (movedObject is NonPlayerCharacter && !this.Visible.Contains(id))
            {
                this.Mistakes.Add($"{id} moved, but it isn't visible");
            }
        });
    }

    private void ExpectVisible(ushort id, string what)
    {
        if (!this.Visible.Contains(id))
        {
            this.Mistakes.Add($"{id} {what}, but it isn't visible");
        }
    }

    private ValueTask AppearAsync(string kind, IEnumerable<ushort> ids, bool isNew)
    {
        ushort[] all = [.. ids];
        return this.WriteAsync($"{kind} {string.Join(',', all)}{(isNew ? " new" : string.Empty)}", () => this.Mistakes.AddRange(all.Where(x => !this.Visible.Add(x)).Select(x => $"{x} appeared twice")));
    }

    private ValueTask DisappearAsync(string kind, IEnumerable<ushort> ids)
    {
        ushort[] all = [.. ids];
        return this.WriteAsync($"{kind} {string.Join(',', all)}", () => this.Mistakes.AddRange(all.Where(x => !this.Visible.Remove(x)).Select(x => $"{x} disappeared, but it wasn't visible")));
    }

    private async ValueTask WriteAsync(string line, Action check)
    {
        if (this.BeforeView is { } action)
        {
            await action().ConfigureAwait(false);
        }

        lock (this._lock)
        {
            this._log.Add(line);
            check();
        }
    }
}
