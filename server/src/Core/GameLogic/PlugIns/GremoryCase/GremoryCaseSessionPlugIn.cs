// <copyright file="GremoryCaseSessionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;

/// <summary>Manages Gremory Case loaded-session flags and pending reward claims.</summary>
[Guid("C41D7E2A-6B3F-4A95-8E10-2F7D5B9C3A64")]
[PlugIn]
[Display(Name = nameof(PlugInResources.GremoryCaseSessionPlugIn_Name), Description = nameof(PlugInResources.GremoryCaseSessionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class GremoryCaseSessionPlugIn : IPlayerStateChangedPlugIn
{
    private static readonly ConditionalWeakTable<Player, StrongBox<bool>> LoadedFlags = [];

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly object _sync = new();
    private readonly List<GremoryCaseEntry> _pending = [];

    /// <summary>Marks the Gremory Case list as loaded for <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    public static void MarkLoaded(Player player) => LoadedFlags.GetOrCreateValue(player).Value = true;

    /// <summary>Returns whether the Gremory Case list has been loaded in the current world session.</summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> if loaded in the current session.</returns>
    public static bool IsLoaded(Player player) => LoadedFlags.TryGetValue(player, out var box) && box.Value;

    /// <summary>Forgets the loaded state so a claim cannot proceed until reloaded.</summary>
    /// <param name="player">The player.</param>
    public static void Forget(Player player)
    {
        if (LoadedFlags.TryGetValue(player, out var box))
        {
            box.Value = false;
        }
    }

    /// <summary>Enqueues a pending reward entry for later claim.</summary>
    /// <param name="entry">The reward entry to enqueue.</param>
    public void EnqueueReward(GremoryCaseEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.RewardId == Guid.Empty)
        {
            throw new ArgumentException("RewardId must not be empty.", nameof(entry));
        }

        lock (this._sync)
        {
            this._pending.RemoveAll(e => e.RewardId == entry.RewardId);
            this._pending.Add(entry);
        }
    }

    /// <summary>Returns active non-expired rewards visible to <paramref name="player"/>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The active rewards ordered by earliest expiry first.</returns>
    public IReadOnlyList<GremoryCaseEntry> GetPendingRewards(Player player, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(player);
        var now = DateTime.SpecifyKind(utcNow.ToUniversalTime(), DateTimeKind.Utc);
        lock (this._sync)
        {
            this._pending.RemoveAll(e => e.ExpiresAtUtc <= now);
            return this._pending
                .Where(e => MatchesPlayer(e, player))
                .OrderBy(e => e.ExpiresAtUtc)
                .ToList();
        }
    }

    /// <summary>Builds the JSON payload for <c>F5:62</c> Gremory Case list responses.</summary>
    /// <param name="player">The player.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The serialized JSON payload.</returns>
    public string BuildListJson(Player player, DateTime utcNow)
    {
        var items = this.GetPendingRewards(player, utcNow)
            .Select(e => new
            {
                rewardId = e.RewardId,
                group = e.ItemGroup,
                number = e.ItemNumber,
                level = e.ItemLevel,
                durability = e.Durability,
                source = e.Source,
                expiresAtUtc = e.ExpiresAtUtc,
            })
            .ToList();

        return JsonSerializer.Serialize(new { ok = true, items }, JsonOptions);
    }

    /// <summary>Attempts to claim a pending Gremory Case reward into <paramref name="player"/>'s inventory.</summary>
    /// <param name="player">The claiming player.</param>
    /// <param name="rewardId">The reward identifier.</param>
    /// <param name="authCode">Optional authorization code supplied by the client.</param>
    /// <returns>The claim result and error code when rejected.</returns>
    public async ValueTask<(bool Ok, string Error)> TryClaimAsync(Player player, Guid rewardId, uint authCode)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (!IsLoaded(player))
        {
            return (false, "not_loaded");
        }

        if (rewardId == Guid.Empty)
        {
            return (false, "invalid_id");
        }

        if (player.HasOfferedItems)
        {
            return (false, "trade_open");
        }

        var now = DateTime.SpecifyKind(player.GameContext.Clock.UtcNow.ToUniversalTime(), DateTimeKind.Utc);
        GremoryCaseEntry? entry;
        lock (this._sync)
        {
            entry = this._pending.FirstOrDefault(e => e.RewardId == rewardId && MatchesPlayer(e, player));
            if (entry is null)
            {
                return (false, "not_found");
            }
        }

        if (entry.ExpiresAtUtc <= now)
        {
            lock (this._sync)
            {
                this._pending.RemoveAll(e => e.RewardId == rewardId);
            }

            return (false, "expired");
        }

        if (entry.AuthCode != 0 && entry.AuthCode != authCode)
        {
            return (false, "invalid_auth");
        }

        if (player.Inventory is not { } inventory)
        {
            return (false, "no_inventory");
        }

        var definition = player.GameContext.Configuration.Items.FirstOrDefault(
            i => i.Group == entry.ItemGroup && i.Number == entry.ItemNumber);
        if (definition is null)
        {
            return (false, "missing_definition");
        }

        var item = player.PersistenceContext.CreateNew<Item>();
        item.Definition = definition;
        item.Level = entry.ItemLevel;
        item.Durability = entry.Durability > 0 ? entry.Durability : Math.Max((byte)1, definition.Durability);

        if (!await inventory.AddItemAsync(item).ConfigureAwait(false))
        {
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            return (false, "no_space");
        }

        // Only remove from _pending AFTER the item has been saved.
        var saved = await player.LeaveIfUnknownAsync(await player.TrySaveProgressAsync().ConfigureAwait(false)).ConfigureAwait(false);
        if (saved is not true)
        {
            if (saved is false)
            {
                await inventory.RemoveItemAsync(item).ConfigureAwait(false);
                await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
            }

            return (false, saved is null ? "save_unknown" : "save_failed");
        }

        lock (this._sync)
        {
            this._pending.RemoveAll(e => e.RewardId == rewardId);
        }

        player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
        return (true, string.Empty);
    }

    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection
            || currentState == PlayerState.Disconnected
            || currentState == PlayerState.Finished)
        {
            Forget(player);
        }

        return default;
    }

    private static bool MatchesPlayer(GremoryCaseEntry entry, Player player)
    {
        var accountName = player.Account?.LoginName ?? string.Empty;
        var characterName = player.SelectedCharacter?.Name ?? string.Empty;
        var accountMatch = !string.IsNullOrEmpty(entry.AccountLoginName)
            && string.Equals(entry.AccountLoginName, accountName, StringComparison.OrdinalIgnoreCase);
        var characterMatch = string.IsNullOrEmpty(entry.CharacterName)
            || string.Equals(entry.CharacterName, characterName, StringComparison.OrdinalIgnoreCase);
        return accountMatch && characterMatch;
    }
}
