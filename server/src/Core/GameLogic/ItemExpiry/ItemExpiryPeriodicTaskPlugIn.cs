// <copyright file="ItemExpiryPeriodicTaskPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Collections.Concurrent;
using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;

/// <summary>Periodically removes expired time-limited items from connected players.</summary>
[Guid("B16E8C4D-49F2-4A7E-9B83-2D45A7E91F0C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ItemExpiryPeriodicTaskPlugIn_Name), Description = nameof(PlugInResources.ItemExpiryPeriodicTaskPlugIn_Description), ResourceType = typeof(PlugInResources))]
public sealed class ItemExpiryPeriodicTaskPlugIn : PlayerTaskPlugInBase
{
    /// <summary>The default per-player sweep interval.</summary>
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromSeconds(30);

    private readonly TimeSpan _interval;
    private readonly TimeProvider _timeProvider;
    private readonly IItemExpiryAuditSink? _auditSink;
    private readonly ConcurrentDictionary<Player, DateTimeOffset> _lastSweepByPlayer = new();

    /// <summary>Initializes a new instance of the <see cref="ItemExpiryPeriodicTaskPlugIn"/> class with default settings.</summary>
    public ItemExpiryPeriodicTaskPlugIn()
        : this(null, null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ItemExpiryPeriodicTaskPlugIn"/> class.</summary>
    /// <param name="interval">Optional sweep interval (defaults to 30 seconds).</param>
    /// <param name="timeProvider">Optional clock used to schedule sweeps and evaluate expiration.</param>
    /// <param name="auditSink">Optional audit sink override.</param>
    public ItemExpiryPeriodicTaskPlugIn(
        TimeSpan? interval,
        TimeProvider? timeProvider = null,
        IItemExpiryAuditSink? auditSink = null)
    {
        this._interval = interval is { } value && value >= TimeSpan.Zero ? value : DefaultInterval;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._auditSink = auditSink;
    }

    /// <summary>Gets the configured sweep interval.</summary>
    public TimeSpan Interval => this._interval;

    /// <summary>Evaluates and sweeps expired items for a single <paramref name="player"/> when the interval has elapsed.</summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public ValueTask SweepPlayerAsync(Player player) => this.UpdateAsync(player);

    /// <inheritdoc />
    protected override async ValueTask UpdateAsync(Player player)
    {
        if (player.IsDisconnected || player.PlayerState.CurrentState.IsDisconnectedOrFinished())
        {
            this._lastSweepByPlayer.TryRemove(player, out _);
            return;
        }

        if (player.PlayerState.CurrentState != PlayerState.EnteredWorld)
        {
            return;
        }

        var now = this._timeProvider.GetUtcNow();
        if (this._lastSweepByPlayer.TryGetValue(player, out var last) && now - last < this._interval)
        {
            return;
        }

        this._lastSweepByPlayer[player] = now;

        var removed = await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.IsDisconnected || player.PlayerState.CurrentState.IsDisconnectedOrFinished())
            {
                return (IReadOnlyList<string>)[];
            }

            var list = await ItemExpiration.RemoveExpiredItemsAsync(
                player,
                this._timeProvider.GetUtcNow().UtcDateTime,
                updateClient: true,
                this._auditSink).ConfigureAwait(false);
            if (list.Count > 0)
            {
                await player.SaveProgressAsync().ConfigureAwait(false);
            }

            return list;
        }).ConfigureAwait(false);

        foreach (var name in removed)
        {
            player.ShowMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.TimeLimitedItemEnded, name));
        }
    }
}
