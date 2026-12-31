// <copyright file="ActivityLogPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ActivityLog;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views.NPC;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Records trades, valuable drops/pickups, Chaos mixes, NPC buys/sells, personal store sales, and
/// external Item Market actions into individual PostgreSQL rows (ROADMAP 14.9).
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.ActivityLogPlugIn_Name), Description = nameof(PlugInResources.ActivityLogPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("6E2B8D14-4C93-4F81-9A70-5D3E1C8A2B04")]
public sealed partial class ActivityLogPlugIn :
    IPeriodicTaskPlugIn,
    ISupportCustomConfiguration<ActivityLogConfiguration>,
    ISupportDefaultCustomConfiguration
{
    private static readonly ActivityLogConfiguration DefaultConfiguration = new();
    private long _lastArchiveTicks;
    private ILogger? _logger;
    private StoreBinding? _store;

    /// <inheritdoc />
    public ActivityLogConfiguration? Configuration { get; set; }

    /// <summary>Gets the active <see cref="ActivityLogPlugIn"/> for <paramref name="gameContext"/>.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static ActivityLogPlugIn? Get(IGameContext? gameContext) =>
        gameContext?.PlugInManager?.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<ActivityLogPlugIn>().FirstOrDefault();

    /// <summary>
    /// Determines whether an item should be treated as valuable for drop/pickup logging.
    /// </summary>
    /// <param name="item">The item.</param>
    /// <param name="minLevel">Minimum upgrade level considered valuable for standard items.</param>
    /// <returns><c>true</c> if valuable.</returns>
    public static bool IsValuableItem(Item? item, int minLevel = 7)
    {
        if (item?.Definition is null)
        {
            return false;
        }

        if (item.IsExcellent() || item.IsAncient() || item.SocketCount > 0 || item.Level >= minLevel)
        {
            return true;
        }

        // Wings/cloaks/jewels (group 12), special pets/rings/tickets (group 13 with options/level).
        if (item.Definition.Group == 12)
        {
            return true;
        }

        var name = item.Definition.Name.ValueInNeutralLanguage ?? string.Empty;
        return name.Contains("Jewel", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Box", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Fenrir", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Kondor", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Feather", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Gemstone", StringComparison.OrdinalIgnoreCase)
            || name.Contains("Talisman", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Allows companion plug-ins (such as Item Market 13.9) to append an activity entry cleanly.
    /// </summary>
    /// <param name="entry">The activity entry.</param>
    /// <param name="fileName">Optional state store key.</param>
    /// <param name="retentionDays">Retention days.</param>
    public static void RecordExternal(ActivityLogEntry entry, string? fileName = null, int retentionDays = 30)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsBot)
        {
            return;
        }

        ActivityLogStore.Open(fileName).Append(entry, retentionDays);
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ActivityLogConfiguration();

    /// <inheritdoc />
    public void ForceStart() => Interlocked.Exchange(ref this._lastArchiveTicks, 0);

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var cfg = this.EffectiveConfig();
        var logger = gameContext.LoggerFactory.CreateLogger<ActivityLogPlugIn>();
        Volatile.Write(ref this._logger, logger);
        var binding = Volatile.Read(ref this._store);
        if (binding is not null)
        {
            try
            {
                binding.Store.FlushPending(logger);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Activity log batch could not be stored. Queued records will be retried.");
            }
        }
        var now = DateTime.UtcNow;
        var last = Interlocked.Read(ref this._lastArchiveTicks);
        if (now.Ticks - last < TimeSpan.FromHours(6).Ticks)
        {
            return ValueTask.CompletedTask;
        }

        try
        {
            ActivityLogStore.Open(cfg.FileName).ArchiveExpired(now);
            Interlocked.Exchange(ref this._lastArchiveTicks, now.Ticks);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Activity log archival failed; it will retry on the next tick.");
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Records a completed direct player trade.</summary>
    /// <param name="trader">Initiating trader.</param>
    /// <param name="partner">Partner trader.</param>
    /// <param name="traderItems">Items given by <paramref name="trader"/>.</param>
    /// <param name="partnerItems">Items given by <paramref name="partner"/>.</param>
    /// <param name="traderZen">Zen offered by <paramref name="trader"/>.</param>
    /// <param name="partnerZen">Zen offered by <paramref name="partner"/>.</param>
    public void RecordTrade(ITrader trader, ITrader partner, IReadOnlyList<Item> traderItems, IReadOnlyList<Item> partnerItems, long traderZen, long partnerZen)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled)
        {
            return;
        }

        var gaveSummary = SummarizeItems(traderItems);
        var gotSummary = SummarizeItems(partnerItems);
        var allSerials = JoinItemSerials(traderItems.Concat(partnerItems));
        var summary = $"Gave: {(string.IsNullOrEmpty(gaveSummary) ? "-" : gaveSummary)} | Got: {(string.IsNullOrEmpty(gotSummary) ? "-" : gotSummary)}";

        this.AppendEntry(new ActivityLogEntry
        {
            Kind = ActivityKind.Trade,
            Account = LoginOf(trader),
            Character = trader.Name,
            PartnerAccount = LoginOf(partner),
            PartnerCharacter = partner.Name,
            ItemSummary = summary,
            ItemSerials = allSerials,
            ZenDelta = partnerZen - traderZen,
            Details = $"ZenGave={traderZen};ZenGot={partnerZen}",
            IsBot = IsBotTrader(trader) || IsBotTrader(partner),
        });
    }

    /// <summary>Records a personal store sale/purchase.</summary>
    /// <param name="seller">Store owner.</param>
    /// <param name="buyer">Buyer.</param>
    /// <param name="item">Sold item.</param>
    /// <param name="zen">Zen price if paid in zen.</param>
    /// <param name="otherPrice">Formatted alternate currency price.</param>
    public void RecordPersonalStore(Player seller, Player buyer, Item item, long zen, string? otherPrice)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled)
        {
            return;
        }

        this.AppendEntry(new ActivityLogEntry
        {
            Kind = ActivityKind.PersonalStore,
            Account = LoginOf(seller),
            Character = seller.Name,
            PartnerAccount = LoginOf(buyer),
            PartnerCharacter = buyer.Name,
            ItemSummary = AccountSafetyPlugIn.Describe(item),
            ItemSerials = ItemSerialString(item),
            ZenDelta = zen,
            Details = string.IsNullOrEmpty(otherPrice) ? "Currency=Zen" : $"Price={otherPrice}",
            IsBot = IsBotTrader(seller) || IsBotTrader(buyer),
        });
    }

    /// <summary>Records that a player reached the anti-cheat strike limit (log only: the player stays connected).</summary>
    /// <param name="player">The player.</param>
    /// <param name="violationType">The kind of violation.</param>
    /// <param name="details">What was found.</param>
    public void RecordAntiCheat(Player player, string violationType, string details)
    {
        if (!this.EffectiveConfig().Enabled)
        {
            return;
        }

        this.AppendEntry(new ActivityLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = player.Account?.LoginName ?? string.Empty,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            PartnerCharacter = "Anti-cheat",
            ItemSummary = violationType,
            Details = details,
            IsBot = IsBotTrader(player),
        });
    }

    /// <summary>Records Zen which a player moved between the inventory and the vault.</summary>
    /// <param name="player">The player.</param>
    /// <param name="zen">The change of the Zen in the inventory; negative, when it went into the vault.</param>
    public void RecordVaultZen(Player player, long zen)
        => this.RecordPlayerEvent(player, ActivityKind.VaultZen, zen < 0 ? "Inventory -> vault" : "Vault -> inventory", zen, $"Inventory={player.Money};Vault={player.Vault?.ItemStorage.Money}");

    /// <summary>Records Mount Shards which a player gained or spent.</summary>
    /// <param name="player">The player.</param>
    /// <param name="shards">The change.</param>
    /// <param name="total">The shards afterwards.</param>
    /// <param name="reason">The reason.</param>
    public void RecordMountShards(Player player, int shards, int total, string reason)
        => this.RecordPlayerEvent(player, ActivityKind.MountShards, $"{shards:+0;-0;0} Mount Shards", 0, $"{reason};Total={total}");

    /// <summary>Records that the progress of a player couldn't be saved.</summary>
    /// <param name="player">The player.</param>
    public void RecordSaveFailure(Player player)
        => this.RecordPlayerEvent(player, ActivityKind.SaveFailure, "Progress not saved", 0, player.SavesDisabled ? "Disconnected without a save" : "The next save tries again");

    private void RecordPlayerEvent(Player player, ActivityKind kind, string summary, long zen, string details)
    {
        if (!this.EffectiveConfig().Enabled || string.IsNullOrEmpty(player.Account?.LoginName))
        {
            return;
        }

        this.AppendEntry(new ActivityLogEntry
        {
            TimestampUtc = DateTime.UtcNow,
            Kind = kind,
            Account = player.Account.LoginName,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            ItemSummary = summary,
            ZenDelta = zen,
            Details = details,
            IsBot = IsBotTrader(player),
        });
    }

    /// <summary>Records an item drop onto the floor (filtered by value when configured).</summary>
    /// <param name="player">Dropping player.</param>
    /// <param name="item">Dropped item.</param>
    /// <param name="mapName">Map name.</param>
    public void RecordDrop(Player player, Item item, string mapName)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled || (cfg.OnlyValuableDropsAndPickups && !IsValuableItem(item, cfg.MinValuableDropLevel)))
        {
            return;
        }

        this.RecordItemStates(ActivityKind.Drop, player, $"Map={mapName}", before: CaptureItems([item]));
    }

    /// <summary>Records an item pickup from the floor (filtered by value when configured).</summary>
    /// <param name="player">Picking player.</param>
    /// <param name="item">Picked-up or target stacked item.</param>
    /// <param name="mapName">Map name.</param>
    /// <param name="stackTarget">Existing inventory stack if the dropped item was merged.</param>
    public void RecordPickup(Player player, Item item, string mapName, Item? stackTarget = null)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled || (cfg.OnlyValuableDropsAndPickups && !IsValuableItem(item, cfg.MinValuableDropLevel)))
        {
            return;
        }

        this.RecordItemStates(ActivityKind.Pickup, player, $"Map={mapName}",
            before: CaptureItems([item]), after: CaptureItems([stackTarget ?? item]), pickupQuantity: item.IsStackable() ? item.Durability : 1);
    }

    /// <summary>Records a Chaos Machine or NPC crafting attempt and output.</summary>
    /// <param name="player">Crafter.</param>
    /// <param name="result">Crafting result.</param>
    /// <param name="resultItem">Created output item, if any.</param>
    /// <param name="npcName">Crafting NPC or mix name.</param>
    public void RecordChaosMix(Player player, CraftingResult result, Item? resultItem, string npcName)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled)
        {
            return;
        }

        this.AppendEntry(new ActivityLogEntry
        {
            Kind = ActivityKind.ChaosMix,
            Account = LoginOf(player),
            Character = player.Name,
            PartnerCharacter = npcName,
            ItemSummary = resultItem is not null ? AccountSafetyPlugIn.Describe(resultItem) : result.ToString(),
            ItemSerials = resultItem is not null ? ItemSerialString(resultItem) : string.Empty,
            Details = $"Result={result}",
            IsBot = IsBotTrader(player),
        });
    }

    /// <summary>Records a purchase from an NPC merchant.</summary>
    /// <param name="player">Buyer.</param>
    /// <param name="item">Purchased item.</param>
    /// <param name="npcName">Merchant NPC name.</param>
    /// <param name="price">Zen paid.</param>
    public void RecordNpcBuy(Player player, Item item, string npcName, long price)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled)
        {
            return;
        }

        this.AppendEntry(new ActivityLogEntry
        {
            Kind = ActivityKind.NpcBuy,
            Account = LoginOf(player),
            Character = player.Name,
            PartnerCharacter = npcName,
            ItemSummary = AccountSafetyPlugIn.Describe(item),
            ItemSerials = ItemSerialString(item),
            ZenDelta = -price,
            Details = $"Npc={npcName}",
            IsBot = IsBotTrader(player),
        });
    }

    /// <summary>Records a sale to an NPC merchant.</summary>
    /// <param name="player">Seller.</param>
    /// <param name="item">Sold item.</param>
    /// <param name="npcName">Merchant NPC name.</param>
    /// <param name="price">Zen received.</param>
    public void RecordNpcSell(Player player, Item item, string npcName, long price)
    {
        var cfg = this.EffectiveConfig();
        if (!cfg.Enabled)
        {
            return;
        }

        this.AppendEntry(new ActivityLogEntry
        {
            Kind = ActivityKind.NpcSell,
            Account = LoginOf(player),
            Character = player.Name,
            PartnerCharacter = npcName,
            ItemSummary = AccountSafetyPlugIn.Describe(item),
            ItemSerials = ItemSerialString(item),
            ZenDelta = price,
            Details = $"Npc={npcName}",
            IsBot = IsBotTrader(player),
        });
    }

    private static bool IsBotTrader(ITrader? trader)
        => trader is Player player && (Bots.BotFairnessRules.IsBot(player) || player is Bots.BotPlayer || player.IsTemplatePlayer);

    private static string LoginOf(ITrader trader) =>
        trader is Player { IsTemplatePlayer: false, Account.LoginName: { Length: > 0 } login }
            ? login
            : trader.Name;

    private static string ItemSerialString(Item item) => item.EnsureSerial().ToString("N");

    private static string JoinItemSerials(IEnumerable<Item> items) => string.Join(",", items.Select(ItemSerialString).Distinct());

    private static string SummarizeItems(IReadOnlyList<Item> items) =>
        string.Join(", ", items.Select(AccountSafetyPlugIn.Describe));

    private ActivityLogConfiguration EffectiveConfig() => this.Configuration ?? DefaultConfiguration;

    private void AppendEntry(ActivityLogEntry entry)
    {
        if (entry.IsBot)
        {
            return;
        }

        var cfg = this.EffectiveConfig();
        var binding = Volatile.Read(ref this._store);
        if (binding is null || !string.Equals(binding.FileName, cfg.FileName, StringComparison.Ordinal))
        {
            var next = new StoreBinding(cfg.FileName, ActivityLogStore.Open(cfg.FileName));
            var previous = Interlocked.CompareExchange(ref this._store, next, binding);
            if (previous == binding)
            {
                if (previous is not null && !string.Equals(previous.FileName, next.FileName, StringComparison.Ordinal))
                {
                    var logger = Volatile.Read(ref this._logger) ?? Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
                    try
                    {
                        previous.Store.FlushPending(logger);
                    }
                    catch (Exception ex)
                    {
                        logger.LogWarning(ex, "Activity log batch for {FileName} could not be stored when switching log files.", previous.FileName);
                    }
                }

                binding = next;
            }
            else
            {
                binding = Volatile.Read(ref this._store) ?? next;
            }
        }

        binding.Store.Enqueue(entry, cfg.RetentionDays);
    }

    private sealed record StoreBinding(string FileName, ActivityLogStore Store);
}
