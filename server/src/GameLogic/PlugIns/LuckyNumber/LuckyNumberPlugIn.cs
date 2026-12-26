// <copyright file="LuckyNumberPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LuckyNumber;

using System.Runtime.InteropServices;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Daily lucky number plug-in (OFF by default): players pick a number in game (<kbd>L</kbd>) or on the website,
/// a draw runs daily at the configured Sydney wall-clock time, and winners receive coins and jewels.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.LuckyNumberPlugIn_Name), Description = nameof(PlugInResources.LuckyNumberPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("2B8F7E31-1D94-4C05-B87E-442A691E73D0")]
public sealed class LuckyNumberPlugIn :
    IPeriodicTaskPlugIn,
    IPlayerStateChangedPlugIn,
    ISupportCustomConfiguration<LuckyNumberConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private (LuckyNumberConfiguration Config, LuckyNumberEngine Engine)? _engine;
    private DateTime _lastDrawCheckUtc = DateTime.MinValue;

    /// <inheritdoc />
    public LuckyNumberConfiguration? Configuration { get; set; }

    /// <summary>Gets the active <see cref="LuckyNumberPlugIn"/> for a game context, or <c>null</c> when disabled.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The active plug-in, or <c>null</c>.</returns>
    public static LuckyNumberPlugIn? Get(IGameContext gameContext) =>
        gameContext.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<LuckyNumberPlugIn>().FirstOrDefault();

    /// <summary>Lookup helper for item names.</summary>
    /// <param name="configuration">The game configuration.</param>
    /// <returns>Item name resolver.</returns>
    public static Func<short, short, string?> ItemNames(GameConfiguration? configuration) =>
        (group, number) => configuration?.Items?.FirstOrDefault(i => i.Group == group && i.Number == number)?.Name.ValueInNeutralLanguage;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new LuckyNumberConfiguration();

    /// <summary>Gets or creates the engine for the current configuration.</summary>
    /// <returns>The engine.</returns>
    public LuckyNumberEngine GetEngine()
    {
        var cfg = this.Configuration ??= new LuckyNumberConfiguration();
        if (this._engine is { } cached && ReferenceEquals(cached.Config, cfg))
        {
            return cached.Engine;
        }

        var engine = new LuckyNumberEngine(cfg, LuckyNumberStore.Open(cfg.FileName), enabled: true);
        this._engine = (cfg, engine);
        return engine;
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var utcNow = DateTime.UtcNow;
        if (utcNow - this._lastDrawCheckUtc < TimeSpan.FromSeconds(15))
        {
            return;
        }

        this._lastDrawCheckUtc = utcNow;
        var engine = this.GetEngine();
        engine.GivesCoins = MissionCoinGranter.CoinRewardsAllowed(gameContext);
        var outcomes = engine.DrawDueRounds(utcNow);
        foreach (var outcome in outcomes)
        {
            await PayAndAnnounceOutcomeAsync(gameContext, engine, outcome, this).ConfigureAwait(false);
        }

        if (outcomes.Count == 0)
        {
            await PayWinnersAsync(gameContext.PersistenceContextProvider, gameContext.Configuration, gameContext.LoggerFactory.CreateLogger<LuckyNumberPlugIn>(), engine, engine.GetUnpaidWinners()).ConfigureAwait(false);
        }
    }

    /// <summary>Pays coin prizes for a drawn round and announces the winning number to online players.</summary>
    /// <param name="persistence">The persistence provider.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="gameContexts">Optional running game contexts to announce to.</param>
    /// <param name="engine">The lucky number engine.</param>
    /// <param name="outcome">The draw outcome.</param>
    public static async ValueTask PayAndAnnounceAsync(
        HNMO.Persistence.IPersistenceContextProvider persistence,
        HNMO.DataModel.Configuration.GameConfiguration configuration,
        IReadOnlyList<IGameContext> gameContexts,
        LuckyNumberEngine engine,
        LuckyNumberDrawOutcome outcome)
    {
        var logger = gameContexts.FirstOrDefault()?.LoggerFactory.CreateLogger<LuckyNumberPlugIn>() ?? (ILogger)NullLogger.Instance;
        await PayWinnersAsync(persistence, configuration, logger, engine, outcome.Winners.Where(LuckyNumberEngine.IsUnpaid).Select(winner => (outcome.DateKey, winner))).ConfigureAwait(false);

        foreach (var ctx in gameContexts)
        {
            var plugin = Get(ctx);
            await ctx.ForEachPlayerAsync(async player =>
            {
                var msg = player.Culture.TwoLetterISOLanguageName == "vi"
                    ? $"[Con số may mắn {outcome.DateKey}] Kết quả hôm nay: {outcome.DrawnNumber:00} ({outcome.Winners.Count} người trúng giải)!"
                    : $"[Lucky Number {outcome.DateKey}] Winning number: {outcome.DrawnNumber:00} ({outcome.Winners.Count} winner(s))!";
                await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(msg, MessageType.GoldenCenter)).ConfigureAwait(false);
                if (plugin is not null && player.SelectedCharacter is not null)
                {
                    await plugin.SendStateAsync(player, requested: false).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the reference of a winner's coins. All seasons save the coins in the same database, but each has its own draw: the
    /// same account may win with the same number in two of them on one day.
    /// </summary>
    /// <param name="season">The season of the draw.</param>
    /// <param name="dateKey">The date key of the round.</param>
    /// <param name="winner">The winner.</param>
    /// <returns>The reference; the one of Season 6.3 has no season in it, as before.</returns>
    internal static string GetReference(string season, string dateKey, LuckyNumberWinnerEntry winner)
        => $"lucky:{(season == HnmoSeasonInstance.SeasonSix ? string.Empty : season + ":")}{dateKey}:{winner.Number}:{winner.LoginName}";

    /// <summary>
    /// Pays the coins of winners. The reference of the grant is unique in the database, so a payment whose mark is missing
    /// isn't made again. What can't be saved now stays unpaid, and the next check tries it again.
    /// </summary>
    private static async ValueTask PayWinnersAsync(
        HNMO.Persistence.IPersistenceContextProvider persistence,
        GameConfiguration configuration,
        ILogger logger,
        LuckyNumberEngine engine,
        IEnumerable<(string DateKey, LuckyNumberWinnerEntry Winner)> winners)
    {
        if (!engine.GivesCoins)
        {
            // Who won while the cash shop was on is paid when it's on again.
            return;
        }

        foreach (var (dateKey, winner) in winners)
        {
            var reference = GetReference(HnmoSeasonInstance.Current, dateKey, winner);
            CoinGrantResult result;
            try
            {
                result = await MissionCoinGranter.GrantOnceAsync(
                    persistence,
                    configuration,
                    logger,
                    new CoinGrant(winner.LoginName, winner.CoinType, winner.Coins, $"Daily lucky number {dateKey} ({winner.Tier})", reference),
                    "HNMO Lucky Number").ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "The coins {Reference} aren't paid yet, the database didn't answer.", reference);
                return;
            }

            switch (result)
            {
                case CoinGrantResult.Granted or CoinGrantResult.AlreadyGranted:
                    engine.MarkCoinsGranted(dateKey, winner.LoginName, winner.Number);
                    break;
                case CoinGrantResult.NoAccount:
                    logger.LogInformation("The coins {Reference} can't be paid, the account doesn't exist anymore.", reference);
                    engine.MarkAccountGone(dateKey, winner.LoginName, winner.Number);
                    break;
                default:
                    // Not saved: the next check tries it again.
                    break;
            }
        }
    }

    private static ValueTask PayAndAnnounceOutcomeAsync(
        IGameContext gameContext,
        LuckyNumberEngine engine,
        LuckyNumberDrawOutcome outcome,
        LuckyNumberPlugIn plugin) =>
        PayAndAnnounceAsync(gameContext.PersistenceContextProvider, gameContext.Configuration, EventChannels.Running(gameContext), engine, outcome);

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && player.SelectedCharacter is not null)
        {
            await this.SendStateAsync(player, requested: false).ConfigureAwait(false);
        }
    }

    /// <summary>Sends the player's current lucky number state via <c>F5 35</c>.</summary>
    /// <param name="player">The player.</param>
    /// <param name="requested">Whether requested explicitly by the client.</param>
    /// <param name="actionResult">Optional action result code.</param>
    /// <param name="messageEn">Optional English message.</param>
    /// <param name="messageVi">Optional Vietnamese message.</param>
    /// <returns>A task representing the send.</returns>
    public async ValueTask SendStateAsync(
        Player player,
        bool requested,
        string? actionResult = null,
        string? messageEn = null,
        string? messageVi = null)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        var engine = this.GetEngine();
        engine.GivesCoins = MissionCoinGranter.CoinRewardsAllowed(player.GameContext);
        var json = LuckyNumberStateWriter.WriteAccountState(
            engine,
            login,
            DateTime.UtcNow,
            ItemNames(player.GameContext.Configuration),
            actionResult,
            messageEn,
            messageVi);
        await player.InvokeViewPlugInAsync<IHnmoLuckyNumberViewPlugIn>(p => p.ShowLuckyNumberAsync(json, requested)).ConfigureAwait(false);
    }

    /// <summary>Handles an in-game pick request.</summary>
    /// <param name="player">The player.</param>
    /// <param name="number">The picked number.</param>
    /// <returns>A task representing the action.</returns>
    public async ValueTask PickAsync(Player player, int number)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        var engine = this.GetEngine();
        var cost = Math.Max(0, engine.Configuration.EntryCostZen);
        if (cost > 0 && player.Money < cost)
        {
            var en = $"Need {cost:N0} Zen to pick a lucky number.";
            var vi = $"Cần {cost:N0} Zen để chọn số may mắn.";
            await this.NotifyAndSendAsync(player, "notEnoughZen", en, vi).ConfigureAwait(false);
            return;
        }

        var outcome = engine.Pick(login, player.SelectedCharacter?.Name ?? login, number, DateTime.UtcNow, "game");
        if (outcome == LuckyNumberPickResult.Success && cost > 0 && !player.TryRemoveMoney(cost))
        {
            // Refund edge case if balance changed concurrently; cost check passed above.
            await this.NotifyAndSendAsync(player, "notEnoughZen", "Not enough Zen.", "Không đủ Zen.").ConfigureAwait(false);
            return;
        }

        var (enMsg, viMsg) = outcome switch
        {
            LuckyNumberPickResult.Success => ($"Picked lucky number {number:00}!", $"Đã chọn số may mắn {number:00}!"),
            LuckyNumberPickResult.OutOfRange => ($"Number must be between {engine.Configuration.MinNumber} and {engine.Configuration.MaxNumber}.", $"Số phải từ {engine.Configuration.MinNumber} đến {engine.Configuration.MaxNumber}."),
            LuckyNumberPickResult.DailyLimitReached => ("You already reached today's pick limit.", "Bạn đã đạt giới hạn chọn số hôm nay."),
            LuckyNumberPickResult.DuplicateNumber => ("You already picked that number for this draw.", "Bạn đã chọn số này cho kỳ quay hôm nay."),
            LuckyNumberPickResult.AlreadyDrawn => ($"Today's number is already drawn. You can pick for tomorrow from {LuckyNumberEngine.ParseDrawTime(engine.Configuration.DrawTime):HH:mm}.", $"Hôm nay đã quay số rồi. Bạn chọn số cho ngày mai được từ {LuckyNumberEngine.ParseDrawTime(engine.Configuration.DrawTime):HH:mm}."),
            _ => ("Daily lucky number is currently turned off.", "Tính năng Con số may mắn hiện đang tắt."),
        };

        await this.NotifyAndSendAsync(player, outcome.ToString(), enMsg, viMsg).ConfigureAwait(false);
    }

    /// <summary>Delivers owed lucky-number jewels into the player's inventory.</summary>
    /// <param name="player">The player.</param>
    /// <returns>A task representing the claim.</returns>
    public async ValueTask ClaimOwedAsync(Player player)
    {
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        var engine = this.GetEngine();
        var owed = engine.PeekOwed(login);
        if (owed.Count == 0)
        {
            await this.NotifyAndSendAsync(player, "noneOwed", "No waiting rewards to claim.", "Không có quà chờ nhận.").ConfigureAwait(false);
            return;
        }

        var claimed = 0;
        var bagFull = false;
        foreach (var entry in owed)
        {
            var giftReward = new GiftCodeOwedReward
            {
                Items =
                [
                    new GiftCodeItem { Group = (byte)entry.Group, Number = (short)entry.Number, Count = Math.Max(1, entry.Count) },
                ],
            };

            if (await GiftCodeRewards.GiveGoodsAsync(player, giftReward).ConfigureAwait(false))
            {
                engine.RemoveOwed(login, entry.Id);
                claimed++;
            }
            else
            {
                bagFull = true;
                break;
            }
        }

        var en = bagFull
            ? $"Claimed {claimed} reward(s); make more room in your bag for the rest."
            : $"Claimed {claimed} lucky number reward(s)!";
        var vi = bagFull
            ? $"Đã nhận {claimed} phần quà; hãy dọn thêm chỗ trong túi đồ."
            : $"Đã nhận {claimed} phần quà Con số may mắn!";

        await this.NotifyAndSendAsync(player, bagFull ? "bagFull" : "claimed", en, vi).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
    }

    private async ValueTask NotifyAndSendAsync(Player player, string code, string en, string vi)
    {
        var notice = player.Culture.TwoLetterISOLanguageName == "vi" ? vi : en;
        await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(notice, MessageType.BlueNormal)).ConfigureAwait(false);
        await this.SendStateAsync(player, requested: true, actionResult: code, messageEn: en, messageVi: vi).ConfigureAwait(false);
    }
}
