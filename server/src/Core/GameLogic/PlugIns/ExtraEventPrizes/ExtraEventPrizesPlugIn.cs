// <copyright file="ExtraEventPrizesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ExtraEventPrizes;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Properties;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Awards optional host-configured extra prizes for Blood Castle, Devil Square, Chaos Castle, Kanturu, Crywolf, invasions, Castle Siege, Raklion, Doppelganger, Imperial Guardian, and Illusion Temple.</summary>
[Guid("B2500002-4E12-4F55-9A11-000000000010")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ExtraEventPrizesPlugIn_Name), Description = nameof(PlugInResources.ExtraEventPrizesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ExtraEventPrizesPlugIn :
    IFeaturePlugIn,
    IMiniGameEndedPlugIn,
    ICastleSiegeStateChangedPlugIn,
    ISupportCustomConfiguration<ExtraEventPrizesConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    /// <summary>State store section key for awarded grant references.</summary>
    public const string SectionKey = "extraEventPrizes";

    /// <summary>State store section key for extra prizes waiting due to full inventory, Zen limit, or save failure.</summary>
    public const string PendingSectionKey = "extraEventPendingPrizes";

    /// <summary>State store section key for extra prize references durably marked in progress before delivery.</summary>
    public const string InProgressSectionKey = "extraEventInProgressPrizes";

    /// <summary>State store section key for accounts durably paused after an uncertain award-ledger persistence failure.</summary>
    public const string PausedAccountsSectionKey = "extraEventPausedAccounts";

    private static readonly ConditionalWeakTable<IGameContext, AwardLedger> ContextLedgers = [];
    private static readonly ConditionalWeakTable<IGameContext, StoreBinding> ContextStores = [];

    /// <inheritdoc />
    public ExtraEventPrizesConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets an optional persistent state store for awarded grant references and waiting prizes.</summary>
    public IHnmoStateStore? StateStore { get; set; }

    /// <summary>Gets or sets the optional state file name used with <see cref="StateStore"/>.</summary>
    public string? StateFileName { get; set; }

    /// <summary>Configures the default persistent store binding used for <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="stateStore">The backing state store.</param>
    /// <param name="fileName">The state file name.</param>
    public static void ConfigureForContext(IGameContext context, IHnmoStateStore stateStore, string fileName)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(stateStore);
        ContextStores.Remove(context);
        ContextStores.Add(context, new StoreBinding(stateStore, fileName));
    }

    /// <summary>Finds the active <see cref="ExtraEventPrizesPlugIn"/> on <paramref name="context"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The enabled plug-in, or <c>null</c> if disabled.</returns>
    public static ExtraEventPrizesPlugIn? Find(IGameContext context)
    {
        var plugIn = new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<ExtraEventPrizesPlugIn>();
        return plugIn?.Configuration is { Enabled: true } ? plugIn : null;
    }

    /// <summary>Gets all waiting extra event prizes queued for <paramref name="characterId"/>.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="characterId">The recipient character identifier.</param>
    /// <returns>Snapshot of waiting prizes.</returns>
    public static IReadOnlyList<PendingExtraEventPrize> GetPendingForCharacter(IGameContext context, Guid characterId)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (store, fileName) = ResolveStore(context, Find(context));
        var ledger = ContextLedgers.GetValue(context, _ => new AwardLedger());
        return ledger.GetPendingForCharacter(characterId, store, fileName, context.LoggerFactory.CreateLogger<ExtraEventPrizesPlugIn>());
    }

    /// <summary>Rolls independent item chances once, clamping counts to 1–20 and levels to 0–15.</summary>
    /// <param name="entries">The configured roll entries.</param>
    /// <param name="nextUnitDouble">Random source returning uniform doubles in <c>[0, 1)</c>.</param>
    /// <returns>The winning normalized reward items.</returns>
    public static IReadOnlyList<HnmoRewardItemConfig> RollItemsOnce(
        IEnumerable<ExtraEventPrizeRollItem>? entries,
        Func<double> nextUnitDouble)
    {
        ArgumentNullException.ThrowIfNull(nextUnitDouble);
        if (entries is null)
        {
            return [];
        }

        var winners = new List<HnmoRewardItemConfig>();
        foreach (var entry in entries)
        {
            if (entry is not null && entry.ShouldAward(nextUnitDouble()))
            {
                winners.Add(entry.ToRewardItem());
            }
        }

        return winners;
    }

    /// <summary>Clears the paused-account guard after an operator resolves an unknown save outcome.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="accountLogin">The account login to resume.</param>
    public static void ClearPausedAccount(IGameContext context, string accountLogin)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (string.IsNullOrWhiteSpace(accountLogin))
        {
            return;
        }

        var (store, fileName) = ResolveStore(context, Find(context));
        ContextLedgers.GetValue(context, _ => new AwardLedger()).ClearPausedAccount(
            accountLogin,
            store,
            fileName,
            context.LoggerFactory.CreateLogger<ExtraEventPrizesPlugIn>());
    }

    /// <summary>Attempts to queue a waiting prize entry, rejecting conflicting owner or semantic payload for the same identifier.</summary>
    /// <param name="context">The game context.</param>
    /// <param name="pending">The waiting prize entry.</param>
    /// <param name="logger">Optional logger for conflict diagnostics.</param>
    /// <returns><c>true</c> if queued or idempotently matched; <c>false</c> if rejected due to conflict.</returns>
    public static bool TryQueuePendingPrize(IGameContext context, PendingExtraEventPrize pending, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(pending);
        var (store, fileName) = ResolveStore(context, Find(context));
        var ledger = ContextLedgers.GetValue(context, _ => new AwardLedger());
        return ledger.QueuePending(pending, store, fileName, logger ?? context.LoggerFactory.CreateLogger<ExtraEventPrizesPlugIn>());
    }

    /// <summary>Attempts to deliver any waiting extra event prizes for an entering player inside their save turn.</summary>
    /// <param name="player">The entering player.</param>
    /// <returns>The number of waiting prizes delivered.</returns>
    public static async ValueTask<int> DeliverPendingOnLoginAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.SelectedCharacter is not { } character
            || player.GameContext.Realm == RealmKind.Arena
            || BotFairnessRules.IsBot(player))
        {
            return 0;
        }

        var (store, fileName) = ResolveStore(player.GameContext, Find(player.GameContext));
        var ledger = ContextLedgers.GetValue(player.GameContext, _ => new AwardLedger());
        if (!ledger.TryEnsureLoaded(store, fileName, player.Logger))
        {
            return 0;
        }

        if (player.Account?.LoginName is { Length: > 0 } loginName && ledger.IsAccountPaused(loginName, store, fileName, player.Logger))
        {
            return 0;
        }

        var due = ledger.GetPendingForCharacter(character.Id, store, fileName, player.Logger);

        if (due.Count == 0)
        {
            return 0;
        }

        var delivered = 0;
        foreach (var pending in due)
        {
            if (!ledger.TryReservePending(pending.GrantReference, store, fileName, player.Logger))
            {
                continue;
            }

            var reason = string.IsNullOrWhiteSpace(pending.Reason) ? $"Extra event prize: {pending.Kind}" : pending.Reason;
            var outcome = RewardGrantOutcome.SaveFailed;
            try
            {
                var coinsToGrant = pending.CoinsAlreadyGranted ? 0 : pending.Coins;
                outcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(
                    player,
                    pending.Zen,
                    coinsToGrant,
                    pending.CoinType,
                    pending.Items,
                    pending.GrantReference,
                    reason).ConfigureAwait(false);

                // Mixed prize: already-granted coins must never block remaining Zen/items or be paid again.
                if (outcome == RewardGrantOutcome.CoinAlreadyGranted && (pending.Zen > 0 || pending.Items.Count > 0))
                {
                    pending.CoinsAlreadyGranted = true;
                    outcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(
                        player,
                        pending.Zen,
                        0,
                        pending.CoinType,
                        pending.Items,
                        pending.GrantReference,
                        reason).ConfigureAwait(false);
                }
            }
            finally
            {
                if (player.SavesDisabled && player.Account?.LoginName is { Length: > 0 } pausedLogin)
                {
                    ledger.PauseAccount(pausedLogin, store, fileName, player.Logger);
                }

                if (outcome == RewardGrantOutcome.Granted)
                {
                    var marked = ledger.CompletePending(pending.GrantReference, store, fileName, player.Logger);
                    if (!marked && player.Account?.LoginName is { Length: > 0 } failMarkLogin)
                    {
                        ledger.PauseAccount(failMarkLogin, store, fileName, player.Logger);
                    }

                    delivered++;
                    player.ShowMessage(() => player.GetText(
                        $"Your waiting extra event prize ({pending.Kind}) has been delivered.",
                        $"Phần thưởng thêm sự kiện ({pending.Kind}) đang chờ của bạn đã được trao."));
                }
                else if (outcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting)
                {
                    // Goods were delivered while the shop is off; replace or create the waiting entry with coins alone.
                    var persisted = ledger.KeepCoinsOnlyPending(pending, store, fileName, player.Logger);
                    if (persisted && !player.SavesDisabled)
                    {
                        ledger.ReleaseInFlight(pending.GrantReference, store, fileName, player.Logger);
                    }
                    else
                    {
                        // Persist failed or save outcome unknown: keep durable in-progress mark until next start.
                        ledger.ReleaseInFlightOnly(pending.GrantReference);
                    }
                }
                else if (outcome == RewardGrantOutcome.CoinAlreadyGranted && pending.Zen == 0 && pending.Items.Count == 0)
                {
                    var marked = ledger.CompletePending(pending.GrantReference, store, fileName, player.Logger);
                    if (!marked && player.Account?.LoginName is { Length: > 0 } failMarkLogin)
                    {
                        ledger.PauseAccount(failMarkLogin, store, fileName, player.Logger);
                    }
                }
                else if (player.SavesDisabled)
                {
                    // Unknown save outcome: keep durable in-progress entry so a restart never pays twice.
                    ledger.ReleaseInFlightOnly(pending.GrantReference);
                }
                else
                {
                    ledger.ReleaseInFlight(pending.GrantReference, store, fileName, player.Logger);
                }
            }

            if (outcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting)
            {
                player.ShowMessage(() => player.GetText(
                    $"Your extra event prize ({pending.Kind}) items were delivered; the coins are waiting until the shop is back on.",
                    $"Vật phẩm thưởng thêm sự kiện ({pending.Kind}) đã được trao; phần xu đang chờ đến khi cửa hàng mở lại."));
            }
            else if (outcome == RewardGrantOutcome.InventoryFull)
            {
                player.ShowMessage(() => player.GetText(
                    $"Your extra event prize ({pending.Kind}) is still waiting because your inventory is full.",
                    $"Phần thưởng thêm sự kiện ({pending.Kind}) vẫn đang chờ do túi đồ đầy."));
            }
            else if (outcome == RewardGrantOutcome.ZenLimit)
            {
                player.ShowMessage(() => player.GetText(
                    $"Your extra event prize ({pending.Kind}) is still waiting because your Zen is at the limit.",
                    $"Phần thưởng thêm sự kiện ({pending.Kind}) vẫn đang chờ do đã đạt giới hạn Zen."));
            }
        }

        return delivered;
    }

    /// <summary>Awards the configured extra prize for <paramref name="kind"/> to <paramref name="player"/> when enabled, non-empty, and not yet granted for <paramref name="grantReference"/>.</summary>
    /// <param name="player">The recipient player.</param>
    /// <param name="kind">The event category.</param>
    /// <param name="grantReference">Unique idempotent grant reference.</param>
    /// <returns><c>true</c> if a prize was awarded immediately; <c>false</c> if disabled, empty, already granted, queued for later delivery, or rejected.</returns>
    public static async ValueTask<bool> TryAwardAsync(Player player, ExtraEventPrizeKind kind, string grantReference)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (player.GameContext.Realm == RealmKind.Arena || BotFairnessRules.IsBot(player))
        {
            return false;
        }

        var plugIn = Find(player.GameContext);
        var prize = plugIn?.Configuration?.GetPrize(kind);
        if (plugIn is null || prize is null || string.IsNullOrWhiteSpace(grantReference))
        {
            return false;
        }

        var normalizedRef = grantReference.Trim();
        var (store, fileName) = ResolveStore(player.GameContext, plugIn);
        var ledger = ContextLedgers.GetValue(player.GameContext, _ => new AwardLedger());
        if (!ledger.TryEnsureLoaded(store, fileName, player.Logger))
        {
            return false;
        }

        if (player.Account?.LoginName is { Length: > 0 } accountLogin && ledger.IsAccountPaused(accountLogin, store, fileName, player.Logger))
        {
            return false;
        }

        if (!ledger.TryReserve(normalizedRef, store, fileName, player.Logger, allowPending: true))
        {
            return false;
        }

        var reason = $"Extra event prize: {kind}";
        var staged = player.SelectedCharacter is { } stagedChar
            ? new PendingExtraEventPrize
            {
                GrantReference = normalizedRef,
                CharacterId = stagedChar.Id,
                AccountLogin = player.Account?.LoginName ?? string.Empty,
                Kind = kind,
                Zen = prize.Zen,
                Coins = prize.Coins,
                CoinType = prize.CoinType,
                Items = [.. prize.Items.Select(CloneItem)],
                Reason = reason,
                CreatedAtUtc = player.GameContext.Clock.UtcNow.ToUniversalTime(),
            }
            : null;

        // Persist the rolled/configured prize BEFORE attempting delivery so a stop in between never re-rolls or loses it.
        if (staged is not null && !ledger.QueuePending(staged, store, fileName, player.Logger, releaseInFlight: false))
        {
            ledger.ReleaseInFlight(normalizedRef, store, fileName, player.Logger);
            return false;
        }

        var outcome = RewardGrantOutcome.InvalidConfig;
        try
        {
            outcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(
                player,
                prize.Zen,
                prize.Coins,
                prize.CoinType,
                prize.Items,
                normalizedRef,
                reason).ConfigureAwait(false);

            if (outcome == RewardGrantOutcome.CoinAlreadyGranted && (prize.Zen > 0 || prize.Items.Count > 0))
            {
                outcome = await HnmoRewardHelper.TryGrantRewardsDetailedAsync(
                    player,
                    prize.Zen,
                    0,
                    prize.CoinType,
                    prize.Items,
                    normalizedRef,
                    reason).ConfigureAwait(false);
            }
        }
        finally
        {
            if (player.SavesDisabled && player.Account?.LoginName is { Length: > 0 } pausedLogin)
            {
                ledger.PauseAccount(pausedLogin, store, fileName, player.Logger);
            }

            if (outcome == RewardGrantOutcome.Granted)
            {
                var marked = ledger.CompletePending(normalizedRef, store, fileName, player.Logger);
                if (!marked && player.Account?.LoginName is { Length: > 0 } failMarkLogin)
                {
                    ledger.PauseAccount(failMarkLogin, store, fileName, player.Logger);
                }
            }
            else if (outcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting && staged is not null)
            {
                // Goods were delivered while the shop is off; keep or create a coins-only waiting entry for the next login.
                var persisted = ledger.KeepCoinsOnlyPending(staged, store, fileName, player.Logger);
                if (persisted && !player.SavesDisabled)
                {
                    ledger.ReleaseInFlight(normalizedRef, store, fileName, player.Logger);
                }
                else
                {
                    // Persist failed or save outcome unknown: keep durable in-progress mark until next start.
                    ledger.ReleaseInFlightOnly(normalizedRef);
                }
            }
            else if (ShouldQueuePending(outcome) && staged is not null)
            {
                var queued = ledger.QueuePending(staged, store, fileName, player.Logger);
                if (!queued || player.SavesDisabled)
                {
                    // Persist failed or unknown save outcome: keep durable in-progress entry so a restart never pays twice.
                    ledger.ReleaseInFlightOnly(normalizedRef);
                }
                else
                {
                    ledger.ReleaseInFlight(normalizedRef, store, fileName, player.Logger);
                }
            }
            else if (player.SavesDisabled)
            {
                ledger.ReleaseInFlightOnly(normalizedRef);
            }
            else
            {
                ledger.ReleaseInFlight(normalizedRef, store, fileName, player.Logger);
            }
        }

        if (outcome == RewardGrantOutcome.GoodsGrantedCoinsWaiting && player.SelectedCharacter is not null)
        {
            player.ShowMessage(() => player.GetText(
                $"Your extra event prize ({kind}) items were delivered; the coins are waiting until the shop is back on.",
                $"Vật phẩm thưởng thêm sự kiện ({kind}) đã được trao; phần xu đang chờ đến khi cửa hàng mở lại."));
        }
        else if (ShouldQueuePending(outcome) && player.SelectedCharacter is not null)
        {
            if (outcome == RewardGrantOutcome.ZenLimit)
            {
                player.ShowMessage(() => player.GetText(
                    $"Your extra event prize ({kind}) is waiting because your Zen is at the limit.",
                    $"Phần thưởng thêm sự kiện ({kind}) đang được giữ lại do đã đạt giới hạn Zen."));
            }
            else if (outcome == RewardGrantOutcome.InventoryFull)
            {
                player.ShowMessage(() => player.GetText(
                    $"Your extra event prize ({kind}) is waiting because your inventory is full.",
                    $"Phần thưởng thêm sự kiện ({kind}) đang được giữ lại do túi đồ đầy."));
            }
            else
            {
                player.ShowMessage(() => player.GetText(
                    $"Your extra event prize ({kind}) is waiting and will be delivered when you reconnect.",
                    $"Phần thưởng thêm sự kiện ({kind}) đang được giữ lại và sẽ được trao khi đăng nhập lại."));
            }
        }

        return outcome == RewardGrantOutcome.Granted;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new ExtraEventPrizesConfiguration();

    /// <inheritdoc />
    public async ValueTask MiniGameEndedAsync(MiniGameContext miniGame, Player? winner, IReadOnlyCollection<Player> finishers)
    {
        ArgumentNullException.ThrowIfNull(miniGame);
        ArgumentNullException.ThrowIfNull(finishers);

        if (this.Configuration is not { Enabled: true })
        {
            return;
        }

        var (kind, recipients) = miniGame.Definition.Type switch
        {
            MiniGameType.BloodCastle when winner is not null => ((ExtraEventPrizeKind?)ExtraEventPrizeKind.BloodCastle, (IEnumerable<Player>)finishers),
            MiniGameType.DevilSquare => (ExtraEventPrizeKind.DevilSquare, finishers),
            MiniGameType.ChaosCastle when winner is not null => (ExtraEventPrizeKind.ChaosCastle, [winner]),
            MiniGameType.Kanturu when miniGame is KanturuGame { IsWon: true, IsOnlyTower: false } => (ExtraEventPrizeKind.Kanturu, finishers),
            _ => (null, []),
        };

        if (kind is not { } prizeKind || this.Configuration.GetPrize(prizeKind) is null)
        {
            return;
        }

        if (this.Configuration.RecipientMode == ExtraEventRecipientMode.WinnersOnly && winner is not null)
        {
            recipients = [winner];
        }

        var instanceKey = GetInstanceKey(miniGame);
        foreach (var player in recipients.Distinct())
        {
            if (player.SelectedCharacter is not { } character
                || player.GameContext.Realm == RealmKind.Arena
                || BotFairnessRules.IsBot(player))
            {
                continue;
            }

            var grantRef = $"extraprize:{prizeKind}:{instanceKey}:{character.Id:N}";
            await TryAwardAsync(player, prizeKind, grantRef).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask CastleSiegeStateChangedAsync(IGameContext gameContext, CastleSiegeContext context, CastleSiegeState previousState)
    {
        ArgumentNullException.ThrowIfNull(gameContext);
        ArgumentNullException.ThrowIfNull(context);

        if (previousState != CastleSiegeState.Start
            || context.State == CastleSiegeState.Start
            || context.OwnerGuildId is not { } ownerId
            || this.Configuration?.GetPrize(ExtraEventPrizeKind.CastleSiege) is null)
        {
            return;
        }

        var battleKey = context.Period.Start.ToUniversalTime().ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.GuildStatus is not { } guildStatus
                || player.SelectedCharacter is not { } character
                || player.GameContext.Realm == RealmKind.Arena
                || BotFairnessRules.IsBot(player)
                || !await context.IsOwnerAsync(guildStatus.GuildId).ConfigureAwait(false))
            {
                continue;
            }

            var grantRef = $"extraprize:CastleSiege:{battleKey}:{ownerId:N}:{character.Id:N}";
            await TryAwardAsync(player, ExtraEventPrizeKind.CastleSiege, grantRef).ConfigureAwait(false);
        }
    }

    private static bool ShouldQueuePending(RewardGrantOutcome outcome)
        => outcome is RewardGrantOutcome.InventoryFull or RewardGrantOutcome.ZenLimit or RewardGrantOutcome.SaveFailed;

    private static (IHnmoStateStore? Store, string? FileName) ResolveStore(IGameContext context, ExtraEventPrizesPlugIn? plugIn)
    {
        if (plugIn?.StateStore is { } directStore)
        {
            return (directStore, plugIn.StateFileName);
        }

        if (ContextStores.TryGetValue(context, out var binding))
        {
            return (binding.Store, binding.FileName);
        }

        return (null, null);
    }

    private static HnmoRewardItemConfig CloneItem(HnmoRewardItemConfig item) => new()
    {
        Group = item.Group,
        Number = item.Number,
        Level = item.Level,
        Count = item.Count,
        Durability = item.Durability,
        Skill = item.Skill,
        Luck = item.Luck,
        OptionLevel = item.OptionLevel,
        ExcellentOptions = item.ExcellentOptions,
        ClassNumber = item.ClassNumber,
        StatsFirst = item.StatsFirst,
    };

    private static PendingExtraEventPrize ClonePending(PendingExtraEventPrize entry) => new()
    {
        GrantReference = entry.GrantReference,
        CharacterId = entry.CharacterId,
        AccountLogin = entry.AccountLogin,
        Kind = entry.Kind,
        Zen = entry.Zen,
        Coins = entry.Coins,
        CoinType = entry.CoinType,
        CoinsAlreadyGranted = entry.CoinsAlreadyGranted,
        Items = [.. entry.Items.Select(CloneItem)],
        Reason = entry.Reason,
        CreatedAtUtc = entry.CreatedAtUtc,
    };

    private static string GetInstanceKey(MiniGameContext miniGame) => miniGame switch
    {
        ScoredMiniGame scored => scored.InstanceId.ToString("N"),
        HostedMiniGame hosted => hosted.RefundInstanceId.ToString("N"),
        _ => miniGame.Definition.GetId().ToString("N"),
    };

    private sealed record StoreBinding(IHnmoStateStore Store, string FileName);

    private sealed class AwardLedger
    {
        private readonly Lock _gate = new();
        private readonly HashSet<string> _awarded = new(StringComparer.Ordinal);
        private readonly Dictionary<string, PendingExtraEventPrize> _pending = new(StringComparer.Ordinal);
        private readonly HashSet<string> _inProgress = new(StringComparer.Ordinal);
        private readonly HashSet<string> _inFlight = new(StringComparer.Ordinal);
        private readonly HashSet<string> _pausedAccounts = new(StringComparer.OrdinalIgnoreCase);
        private IHnmoStateStore? _loadedStore;

        public bool TryEnsureLoaded(IHnmoStateStore? store, string? fileName, ILogger? logger = null)
        {
            lock (this._gate)
            {
                return this.EnsureLoadedLocked(store, fileName, logger);
            }
        }

        public bool IsAccountPaused(string accountLogin, IHnmoStateStore? store = null, string? fileName = null, ILogger? logger = null)
        {
            lock (this._gate)
            {
                if (!this.EnsureLoadedLocked(store, fileName, logger))
                {
                    return true;
                }

                return this._pausedAccounts.Contains(accountLogin);
            }
        }

        public void PauseAccount(string accountLogin, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                this._pausedAccounts.Add(accountLogin);
                this.PersistPausedAccountsLocked(store, fileName, logger);
            }
        }

        public void ClearPausedAccount(string accountLogin, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                if (!this.EnsureLoadedLocked(store, fileName, logger))
                {
                    return;
                }

                if (this._pausedAccounts.Remove(accountLogin))
                {
                    this.PersistPausedAccountsLocked(store, fileName, logger);
                }
            }
        }

        public IReadOnlyList<PendingExtraEventPrize> GetPendingForCharacter(Guid characterId, IHnmoStateStore? store, string? fileName, ILogger? logger = null)
        {
            lock (this._gate)
            {
                if (!this.EnsureLoadedLocked(store, fileName, logger))
                {
                    return [];
                }

                return [.. this._pending.Values
                    .Where(p => p.CharacterId == characterId
                        && !this._awarded.Contains(p.GrantReference)
                        && !this._inProgress.Contains(p.GrantReference))
                    .OrderBy(p => p.CreatedAtUtc)
                    .ThenBy(p => p.GrantReference, StringComparer.Ordinal)
                    .Select(ClonePending)];
            }
        }

        public bool TryReserve(string grantRef, IHnmoStateStore? store, string? fileName, ILogger logger, bool allowPending = false)
        {
            lock (this._gate)
            {
                if (!this.EnsureLoadedLocked(store, fileName, logger))
                {
                    return false;
                }

                if (this._awarded.Contains(grantRef)
                    || this._inProgress.Contains(grantRef)
                    || (!allowPending && this._pending.ContainsKey(grantRef))
                    || !this._inFlight.Add(grantRef))
                {
                    return false;
                }

                this._inProgress.Add(grantRef);
                if (!this.PersistInProgressLocked(store, fileName, logger))
                {
                    this._inProgress.Remove(grantRef);
                    this._inFlight.Remove(grantRef);
                    return false;
                }

                return true;
            }
        }

        public bool TryReservePending(string grantRef, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                if (!this.EnsureLoadedLocked(store, fileName, logger))
                {
                    return false;
                }

                if (this._awarded.Contains(grantRef)
                    || this._inProgress.Contains(grantRef)
                    || !this._pending.ContainsKey(grantRef)
                    || !this._inFlight.Add(grantRef))
                {
                    return false;
                }

                this._inProgress.Add(grantRef);
                if (!this.PersistInProgressLocked(store, fileName, logger))
                {
                    this._inProgress.Remove(grantRef);
                    this._inFlight.Remove(grantRef);
                    return false;
                }

                return true;
            }
        }

        public void Commit(string grantRef, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                this._inFlight.Remove(grantRef);
                this._pending.Remove(grantRef);
                this._awarded.Add(grantRef);
                if (this.PersistAwardedLocked(store, fileName, logger) && this._inProgress.Remove(grantRef))
                {
                    this.PersistInProgressLocked(store, fileName, logger);
                }
            }
        }

        public bool QueuePending(PendingExtraEventPrize pending, IHnmoStateStore? store, string? fileName, ILogger logger, bool releaseInFlight = true)
        {
            lock (this._gate)
            {
                if (!this.EnsureLoadedLocked(store, fileName, logger))
                {
                    return false;
                }

                if (releaseInFlight)
                {
                    this._inFlight.Remove(pending.GrantReference);
                }

                if (this._awarded.Contains(pending.GrantReference))
                {
                    return true;
                }

                if (this._pending.TryGetValue(pending.GrantReference, out var existing))
                {
                    if (IsSemanticallyEqual(existing, pending))
                    {
                        return true;
                    }

                    logger.LogWarning(
                        "Rejected conflicting extra event prize re-queue for reference '{Reference}' (owner or payload mismatch).",
                        pending.GrantReference);
                    return false;
                }

                this._pending[pending.GrantReference] = ClonePending(pending);
                if (!this.PersistPendingLocked(store, fileName, logger))
                {
                    this._pending.Remove(pending.GrantReference);
                    return false;
                }

                return true;
            }
        }

        public bool CompletePending(string grantRef, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                this._inFlight.Remove(grantRef);
                this._awarded.Add(grantRef);
                var awardedOk = this.PersistAwardedLocked(store, fileName, logger);
                if (!awardedOk)
                {
                    // Keep grantRef in both pending and durable in-progress so a restart never pays twice.
                    return false;
                }

                var pendingOk = true;
                if (this._pending.Remove(grantRef))
                {
                    pendingOk = this.PersistPendingLocked(store, fileName, logger);
                }

                if (pendingOk && this._inProgress.Remove(grantRef))
                {
                    this.PersistInProgressLocked(store, fileName, logger);
                }

                return pendingOk;
            }
        }

        public bool KeepCoinsOnlyPending(PendingExtraEventPrize template, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                var grantRef = template.GrantReference;
                var hadPrevious = this._pending.TryGetValue(grantRef, out var previous);
                var updated = ClonePending(hadPrevious ? previous! : template);
                updated.Zen = 0;
                updated.Items = [];
                updated.CoinsAlreadyGranted = false;

                this._pending[grantRef] = updated;
                if (!this.PersistPendingLocked(store, fileName, logger))
                {
                    if (hadPrevious)
                    {
                        this._pending[grantRef] = previous!;
                    }
                    else
                    {
                        this._pending.Remove(grantRef);
                    }

                    return false;
                }

                return true;
            }
        }

        public void ReleaseInFlightOnly(string grantRef)
        {
            lock (this._gate)
            {
                this._inFlight.Remove(grantRef);
            }
        }

        public void ReleaseInFlight(string grantRef, IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            lock (this._gate)
            {
                this._inFlight.Remove(grantRef);
                if (this._inProgress.Remove(grantRef))
                {
                    this.PersistInProgressLocked(store, fileName, logger);
                }
            }
        }

        private static bool IsSemanticallyEqual(PendingExtraEventPrize a, PendingExtraEventPrize b)
            => string.Equals(a.AccountLogin, b.AccountLogin, StringComparison.OrdinalIgnoreCase)
                && a.Kind == b.Kind
                && a.CharacterId == b.CharacterId
                && a.Zen == b.Zen
                && a.Coins == b.Coins
                && a.CoinType == b.CoinType
                && a.Items.Count == b.Items.Count
                && a.Items.Zip(b.Items).All(pair =>
                    pair.First.Group == pair.Second.Group
                    && pair.First.Number == pair.Second.Number
                    && pair.First.Level == pair.Second.Level
                    && pair.First.Count == pair.Second.Count);

        private bool EnsureLoadedLocked(IHnmoStateStore? store, string? fileName, ILogger? logger = null)
        {
            if (store is null || ReferenceEquals(this._loadedStore, store))
            {
                return true;
            }

            List<string>? saved;
            List<string>? inProgress;
            List<string>? paused;
            List<PendingExtraEventPrize>? pending;
            try
            {
                // Read every section before marking the store loaded so a failed read never looks like empty state.
                saved = store.Read<List<string>>(fileName, SectionKey);
                inProgress = store.Read<List<string>>(fileName, InProgressSectionKey);
                paused = store.Read<List<string>>(fileName, PausedAccountsSectionKey);
                pending = store.Read<List<PendingExtraEventPrize>>(fileName, PendingSectionKey);
            }
#pragma warning disable CA1031 // Fail closed on read error so nothing is rolled or queued again until next login.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger?.LogWarning(ex, "Could not read extra event prize state; waiting for next login without rolling or queuing.");
                return false;
            }

            this._loadedStore = store;
            if (saved is not null)
            {
                foreach (var item in saved.Where(s => !string.IsNullOrWhiteSpace(s)))
                {
                    this._awarded.Add(item);
                }
            }

            if (inProgress is not null)
            {
                foreach (var item in inProgress.Where(s => !string.IsNullOrWhiteSpace(s) && !this._awarded.Contains(s)))
                {
                    this._inProgress.Add(item);
                }
            }

            if (paused is not null)
            {
                foreach (var item in paused.Where(s => !string.IsNullOrWhiteSpace(s)))
                {
                    this._pausedAccounts.Add(item);
                }
            }

            if (pending is not null)
            {
                foreach (var entry in pending.Where(p => !string.IsNullOrWhiteSpace(p.GrantReference) && !this._awarded.Contains(p.GrantReference)))
                {
                    this._pending[entry.GrantReference] = ClonePending(entry);
                }
            }

            return true;
        }

        private bool PersistAwardedLocked(IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            if (store is null)
            {
                return true;
            }

            try
            {
                var snapshot = this._awarded.Order(StringComparer.Ordinal).ToList();
                store.Update<List<string>>(fileName, SectionKey, _ => snapshot);
                return true;
            }
#pragma warning disable CA1031 // Keep in-memory ledger updated even if state persistence fails transiently.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Could not persist extra event prize award ledger.");
                return false;
            }
        }

        private bool PersistPendingLocked(IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            if (store is null)
            {
                return true;
            }

            try
            {
                var snapshot = this._pending.Values.OrderBy(p => p.CreatedAtUtc).ThenBy(p => p.GrantReference, StringComparer.Ordinal).Select(ClonePending).ToList();
                store.Update<List<PendingExtraEventPrize>>(fileName, PendingSectionKey, _ => snapshot);
                return true;
            }
#pragma warning disable CA1031 // Keep in-memory pending queue intact even if state persistence fails transiently.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Could not persist waiting extra event prizes.");
                return false;
            }
        }

        private bool PersistInProgressLocked(IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            if (store is null)
            {
                return true;
            }

            try
            {
                var snapshot = this._inProgress.Order(StringComparer.Ordinal).ToList();
                store.Update<List<string>>(fileName, InProgressSectionKey, _ => snapshot);
                return true;
            }
#pragma warning disable CA1031 // Caller fails closed when pre-delivery write fails; post-delivery cleanup stays conservative.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Could not persist in-progress extra event prize markers.");
                return false;
            }
        }

        private bool PersistPausedAccountsLocked(IHnmoStateStore? store, string? fileName, ILogger logger)
        {
            if (store is null)
            {
                return true;
            }

            try
            {
                var snapshot = this._pausedAccounts.Order(StringComparer.OrdinalIgnoreCase).ToList();
                store.Update<List<string>>(fileName, PausedAccountsSectionKey, _ => snapshot);
                return true;
            }
#pragma warning disable CA1031 // In-memory pause and durable in-progress guard remain active if persisting pauses fails.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "Could not persist paused accounts for extra event prizes.");
                return false;
            }
        }
    }
}
