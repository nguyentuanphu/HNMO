// <copyright file="GremoryCaseService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GremoryCase;

using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// The Gremory Case of a player: the list (F5 61 → F5 62), the claim (F5 63 → F5 64 and a fresh list) and the notice
/// when a reward lands (F5 66).
/// </summary>
public static class GremoryCaseService
{
    /// <summary>The days an event reward waits when the host didn't choose.</summary>
    public const int DefaultEventRewardExpiryDays = 7;

    private static readonly object SettingsLock = new();
    private static readonly TimeSpan SettingsCacheTime = TimeSpan.FromSeconds(30);
    private static DateTimeOffset _settingsReadAtUtc = DateTimeOffset.MinValue;
    private static int _cachedExpiryDays = DefaultEventRewardExpiryDays;

    /// <summary>Gets or sets the event reward expiry for tests; <c>null</c> reads the host settings.</summary>
    public static int? EventRewardExpiryDaysOverride { get; set; }

    /// <summary>Gets or sets the host settings file for tests; <c>null</c> uses the one next to the program.</summary>
    public static string? SettingsPathOverride { get; set; }

    /// <summary>
    /// Gets how many days an event reward waits in the Gremory Case before it expires: the host setting
    /// <see cref="HNMO.Interfaces.HostSettings.GremoryEventRewardDays"/> (read at most every 30 seconds), 1-365.
    /// </summary>
    public static int EventRewardExpiryDays
    {
        get
        {
            if (EventRewardExpiryDaysOverride is { } days)
            {
                return days;
            }

            lock (SettingsLock)
            {
                var now = DateTimeOffset.UtcNow;
                if (now - _settingsReadAtUtc >= SettingsCacheTime)
                {
                    var path = SettingsPathOverride ?? HNMO.Interfaces.HostSettingsStore.ResolveDefaultPath(AppContext.BaseDirectory);
                    var read = HNMO.Interfaces.HostSettingsStore.TryLoad(path)?.GremoryEventRewardDays ?? DefaultEventRewardExpiryDays;
                    _cachedExpiryDays = read is >= 1 and <= 365 ? read : DefaultEventRewardExpiryDays;
                    _settingsReadAtUtc = now;
                }

                return _cachedExpiryDays;
            }
        }
    }

    /// <summary>Makes the next read of <see cref="EventRewardExpiryDays"/> read the host settings again.</summary>
    public static void RefreshSettings()
    {
        lock (SettingsLock)
        {
            _settingsReadAtUtc = DateTimeOffset.MinValue;
        }
    }

    /// <summary>
    /// Gets or sets a value indicating whether mini game item rewards which don't fit in the bag go to the Gremory Case
    /// (Season 9, whose clients have the window); otherwise they are dropped as before. Tests set it.
    /// </summary>
    public static bool? KeepsMiniGameRewardsOverride { get; set; }

    /// <summary>Gets a value indicating whether mini game item rewards which don't fit in the bag go to the Gremory Case.</summary>
    public static bool KeepsMiniGameRewards => KeepsMiniGameRewardsOverride ?? HNMO.Interfaces.HnmoSeasonInstance.IsSeasonNine;

    /// <summary>The Gremory Case source of a mini game.</summary>
    /// <param name="type">The mini game type.</param>
    /// <returns>The source.</returns>
    public static GremoryCaseSource SourceOf(MiniGameType type) => type switch
    {
        MiniGameType.BloodCastle => GremoryCaseSource.BloodCastle,
        MiniGameType.DevilSquare => GremoryCaseSource.DevilSquare,
        MiniGameType.ChaosCastle => GremoryCaseSource.ChaosCastle,
        MiniGameType.IllusionTemple => GremoryCaseSource.IllusionTemple,
        _ => GremoryCaseSource.MiniGame,
    };

    /// <summary>Sends the list of the selected character's view; it is then "loaded" for claims.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task.</returns>
    public static async ValueTask SendListAsync(Player player)
    {
        if (player.Account is not { } account || player.SelectedCharacter is not { } character)
        {
            return;
        }

        string json;
        try
        {
            var entries = await GremoryCaseStore.ListAsync(player.GameContext.PersistenceContextProvider, player.GameContext.Configuration, account.GetId(), character.GetId(), player.Logger).ConfigureAwait(false);
            GremoryCaseClaim.MarkLoaded(player);
            json = ListJson(player, entries);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Gremory Case: the list of {Player} couldn't be loaded.", player.Name);
            json = JsonSerializer.Serialize(new { ok = false, error = "notLoaded", max = GremoryCaseStore.MaximumPerView, rewards = Array.Empty<object>(), message = Text(player, "The Gremory Case couldn't be loaded. Try again later.", "Không thể tải Kho Thưởng Gremory. Hãy thử lại sau.") });
        }

        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowGremoryCaseListAsync(json)).ConfigureAwait(false);
    }

    /// <summary>Claims a reward and answers with the result and a fresh list.</summary>
    /// <param name="player">The player.</param>
    /// <param name="rewardId">The reward.</param>
    /// <param name="authCode">Its auth code.</param>
    /// <returns>A task.</returns>
    public static async ValueTask ClaimAsync(Player player, Guid rewardId, int authCode)
    {
        var error = await GremoryCaseClaim.ClaimAsync(player, rewardId, authCode).ConfigureAwait(false);
        var json = JsonSerializer.Serialize(new
        {
            id = rewardId.ToString("N"),
            ok = error == GremoryCaseClaimError.None,
            error = error == GremoryCaseClaimError.None ? string.Empty : ErrorCode(error),
            message = ClaimMessage(player, error),
        });
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowGremoryCaseClaimResultAsync(json)).ConfigureAwait(false);
        if (error != GremoryCaseClaimError.NotLoaded || GremoryCaseClaim.IsLoaded(player))
        {
            await SendListAsync(player).ConfigureAwait(false);
        }
    }

    /// <summary>Gets the key of the marker keeping the original binding of a bound item put in the case (K3).</summary>
    /// <param name="rewardId">The reward.</param>
    /// <returns>The marker key.</returns>
    public static Guid BoundOriginKey(Guid rewardId) => HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.PendingKey("GremoryCase", rewardId);

    /// <summary>
    /// K3: closes the marker of a bound reward's original binding once the reward is claimed or removed (cap, expiry),
    /// so no marker outlives its reward. Its trace stays.
    /// </summary>
    /// <param name="rewardId">The reward.</param>
    /// <param name="logger">The logger.</param>
    public static void ForgetBoundOrigin(Guid rewardId, ILogger logger)
    {
        try
        {
            HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.TakePending(BoundOriginKey(rewardId));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Only a marker: a stale one does no harm (it is read only for this reward, which is gone).
            logger.LogWarning(ex, "Gremory Case: the binding marker of reward {Reward} couldn't be closed.", rewardId);
        }
    }

    /// <summary>
    /// Puts an item (e.g. an event reward which didn't fit in the bag) in the Gremory Case of the player's character and
    /// tells the player, also about the oldest rewards which went to keep the cap.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    /// <param name="source">The source.</param>
    /// <param name="expiresInDays">Days until it expires (0 = never).</param>
    /// <returns>The outcome; <see cref="GremoryCaseAddResult.Uncertain"/> when nobody knows whether it was stored.</returns>
    public static async ValueTask<GremoryCaseAddResult> AddForCharacterAsync(Player player, Item item, GremoryCaseSource source, int expiresInDays)
    {
        if (player.Account is not { } account || player.SelectedCharacter is not { } character || item.Definition is null)
        {
            return new(false, Guid.Empty, [], "invalid");
        }

        // K3: the case keeps the item's description, not the item: a bound item goes in as a bound reward (with its
        // trace), so the item made when it's claimed is bound again.
        var boundTag = item.Serial is { } serial && GiftItemRegistry.IsBound(serial) ? GiftItemRegistry.GetTag(serial) : null;
        var result = await GremoryCaseStore.AddAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            account.GetId(),
            GremoryCaseStorage.Character,
            character.GetId(),
            character.Name,
            GremoryCaseItem.From(item),
            source,
            expiresInDays,
            gift: boundTag is null ? null : (true, boundTag.GrantedBy, string.IsNullOrWhiteSpace(boundTag.Reason) ? "Bound item" : boundTag.Reason),
            "game",
            player.Logger).ConfigureAwait(false);
        if (result.Added && boundTag is not null)
        {
            // The claim makes a new item; it keeps the original binding time, so the auto-unbind clock doesn't restart.
            HNMO.GameLogic.PlayerActions.Items.BoundItemInheritance.AddPending(BoundOriginKey(result.Id), boundTag, "GremoryCase");
        }

        if (result.Added)
        {
            await NotifyAsync(player, GremoryCaseStorage.Character, item.Definition.Name.GetTranslation(player.Culture) ?? item.Definition.Name.ValueInNeutralLanguage, source).ConfigureAwait(false);
            await NotifyEvictedAsync(player, result.Evicted).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Tells an online player which of the oldest rewards went to keep the 50 cap (F5 66, event "removed").</summary>
    /// <param name="player">The player.</param>
    /// <param name="evicted">The removed rewards.</param>
    /// <returns>A task.</returns>
    public static async ValueTask NotifyEvictedAsync(Player player, IReadOnlyList<GremoryCaseEntry> evicted)
    {
        if (evicted.Count == 0)
        {
            return;
        }

        var names = evicted.Select(e => e.Reward.Item.FindDefinition(player.GameContext.Configuration)?.Name.GetTranslation(player.Culture) ?? $"{e.Reward.Item.Group}:{e.Reward.Item.Number}").ToList();
        var list = string.Join(", ", names);
        var json = JsonSerializer.Serialize(new
        {
            @event = "removed",
            removed = names,
            message = Text(player, $"Your Gremory Case was full; the oldest reward(s) were removed: {list}.", $"Kho Thưởng Gremory đã đầy; phần thưởng cũ nhất đã bị xóa: {list}."),
        });
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowGremoryCaseNoticeAsync(json)).ConfigureAwait(false);
    }

    /// <summary>Tells an online player that a reward landed (F5 66).</summary>
    /// <param name="player">The player.</param>
    /// <param name="storage">The storage.</param>
    /// <param name="itemName">The item's name.</param>
    /// <param name="source">The source.</param>
    /// <returns>A task.</returns>
    public static async ValueTask NotifyAsync(Player player, GremoryCaseStorage storage, string itemName, GremoryCaseSource source)
    {
        var (en, vi) = GremoryCaseReward.SourceName(source);
        var json = JsonSerializer.Serialize(new
        {
            storage = storage == GremoryCaseStorage.Account ? "account" : "character",
            name = itemName,
            sourceEn = en,
            sourceVi = vi,
            message = Text(player, $"{itemName} ({en}) is waiting in your Gremory Case (Alt+K).", $"{itemName} ({vi}) đang chờ trong Kho Thưởng Gremory (Alt+K)."),
        });
        await player.InvokeViewPlugInAsync<IHnmoS9ServerFeaturesViewPlugIn>(p => p.ShowGremoryCaseNoticeAsync(json)).ConfigureAwait(false);
    }

    /// <summary>The error code a client gets.</summary>
    /// <param name="error">The error.</param>
    /// <returns>The code.</returns>
    public static string ErrorCode(GremoryCaseClaimError error) => error switch
    {
        GremoryCaseClaimError.NotLoaded => "notLoaded",
        GremoryCaseClaimError.WindowOpen => "windowOpen",
        GremoryCaseClaimError.NotFound => "notFound",
        GremoryCaseClaimError.Gone => "gone",
        GremoryCaseClaimError.NoSpace => "noSpace",
        GremoryCaseClaimError.Busy => "busy",
        GremoryCaseClaimError.SaveFailed => "saveFailed",
        _ => string.Empty,
    };

    /// <summary>Builds the list's JSON.</summary>
    /// <param name="player">The player (language, item names).</param>
    /// <param name="entries">The rewards.</param>
    /// <returns>The JSON.</returns>
    internal static string ListJson(Player player, IReadOnlyList<GremoryCaseEntry> entries)
    {
        var configuration = player.GameContext.Configuration;
        var rewards = entries.Select(e =>
        {
            var r = e.Reward;
            var (en, vi) = GremoryCaseReward.SourceName(r.Source);
            return new
            {
                id = e.Id.ToString("N"),
                auth = r.AuthCode,
                storage = r.Storage == GremoryCaseStorage.Account ? "account" : "character",
                source = (int)r.Source,
                sourceEn = en,
                sourceVi = vi,
                name = r.Item.FindDefinition(configuration)?.Name.GetTranslation(player.Culture) ?? $"Item {r.Item.Group}-{r.Item.Number}",
                group = r.Item.Group,
                number = r.Item.Number,
                level = r.Item.Level,
                durability = (int)r.Item.Durability,
                skill = r.Item.Skill,
                luck = r.Item.HasLuck(),
                option = r.Item.OptionLevel(),
                excellent = r.Item.ExcellentBits(),
                ancient = r.Item.Ancient,
                sockets = r.Item.SocketCount,
                bound = r.IsGift && r.Bound,
                receivedAtUtc = r.ReceivedAtUnixMs,
                expiresAtUtc = r.ExpiresAtUnixMs,
            };
        }).ToList();
        return JsonSerializer.Serialize(new { ok = true, error = string.Empty, max = GremoryCaseStore.MaximumPerView, rewards });
    }

    private static string ClaimMessage(Player player, GremoryCaseClaimError error) => error switch
    {
        GremoryCaseClaimError.None => Text(player, "The reward is in your bag.", "Phần thưởng đã vào túi đồ."),
        GremoryCaseClaimError.NotLoaded => Text(player, "The Gremory Case isn't loaded yet. Open it again.", "Kho Thưởng Gremory chưa được tải. Hãy mở lại."),
        GremoryCaseClaimError.WindowOpen => Text(player, "Put the items from the other window back into your bag first.", "Hãy cất vật phẩm ở cửa sổ khác vào túi đồ trước."),
        GremoryCaseClaimError.NotFound => Text(player, "This reward wasn't found.", "Không tìm thấy phần thưởng này."),
        GremoryCaseClaimError.Gone => Text(player, "This reward no longer exists (claimed, removed or expired).", "Phần thưởng này không còn (đã nhận, đã xoá hoặc hết hạn)."),
        GremoryCaseClaimError.NoSpace => Text(player, "Not enough space in your bag.", "Túi đồ không đủ chỗ."),
        GremoryCaseClaimError.Busy => Text(player, "You can't claim now: close the trade, store or NPC window first.", "Không thể nhận lúc này: hãy đóng giao dịch, cửa hàng hoặc cửa sổ NPC trước."),
        _ => Text(player, "The claim couldn't be saved. Nothing changed; try again.", "Không lưu được việc nhận. Không có gì thay đổi; hãy thử lại."),
    };

    private static string Text(Player player, string en, string vi)
        => string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}

/// <summary>Forgets a player's loaded Gremory Case when the player leaves the world.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.GremoryCaseSessionPlugIn_Name), Description = nameof(PlugInResources.GremoryCaseSessionPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("C41D7E2A-6B3F-4A95-8E10-2F7D5B9C3A64")]
public sealed class GremoryCaseSessionPlugIn : IPlayerStateChangedPlugIn
{
    /// <inheritdoc />
    public ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.CharacterSelection || currentState == PlayerState.Disconnected || currentState == PlayerState.Finished)
        {
            GremoryCaseClaim.Forget(player);
        }

        return ValueTask.CompletedTask;
    }
}
