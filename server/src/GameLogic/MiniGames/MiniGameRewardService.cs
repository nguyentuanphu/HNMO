// <copyright file="MiniGameRewardService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Collections.Concurrent;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Persistence;

/// <summary>
/// Gives the mini game rewards to the players and saves the ranking.
/// It also tracks which reward-relevant monsters have been killed, so that rewards which
/// require a kill can be evaluated.
/// </summary>
internal sealed class MiniGameRewardService
{
    private readonly MiniGameDefinition _definition;
    private readonly IGameContext _gameContext;
    private readonly GameMap _map;
    private readonly Func<IDropGenerator> _dropGeneratorProvider;
    private readonly Func<TimeSpan> _remainingTimeProvider;
    private readonly Func<Player?> _winnerProvider;
    private readonly Func<Player, bool> _isWinner;
    private readonly Func<Player, bool> _isInWinningParty;
    private readonly ILogger _logger;
    private readonly object _owner;
    private readonly ConcurrentDictionary<MonsterDefinition, bool> _rewardRelatedKills;

    // The rewards given in this game (one game run has one service): each reward is given to a player only once, also
    // when the end of the game is handled twice (e.g. a timer and the last monster at the same moment). Compared by
    // reference: the persisted rewards compare by id, which is the same (empty) for rewards which weren't saved yet.
    private readonly ConcurrentDictionary<(Player Player, MiniGameReward Reward), byte> _given = new(GivenRewardComparer.Instance);

    /// <summary>
    /// Initializes a new instance of the <see cref="MiniGameRewardService"/> class.
    /// </summary>
    /// <param name="definition">The definition of the mini game.</param>
    /// <param name="gameContext">The game context, to which the game belongs.</param>
    /// <param name="map">The map on which the game takes place.</param>
    /// <param name="dropGeneratorProvider">A function which returns the currently used drop generator.</param>
    /// <param name="remainingTimeProvider">A function which returns the remaining time of the event.</param>
    /// <param name="winnerProvider">A function which returns the winner of the event, if any.</param>
    /// <param name="isWinner">A function which determines whether a player is a winner of the event.</param>
    /// <param name="isInWinningParty">A function which determines whether a player belongs to the winning party.</param>
    /// <param name="logger">The logger for this instance.</param>
    /// <param name="owner">The owner which is named in the log entries.</param>
    public MiniGameRewardService(
        MiniGameDefinition definition,
        IGameContext gameContext,
        GameMap map,
        Func<IDropGenerator> dropGeneratorProvider,
        Func<TimeSpan> remainingTimeProvider,
        Func<Player?> winnerProvider,
        Func<Player, bool> isWinner,
        Func<Player, bool> isInWinningParty,
        ILogger logger,
        object owner)
    {
        this._definition = definition;
        this._gameContext = gameContext;
        this._map = map;
        this._dropGeneratorProvider = dropGeneratorProvider;
        this._remainingTimeProvider = remainingTimeProvider;
        this._winnerProvider = winnerProvider;
        this._isWinner = isWinner;
        this._isInWinningParty = isInWinningParty;
        this._logger = logger;
        this._owner = owner;
        this._rewardRelatedKills = new(
            this._definition.Rewards
                .Where(r => r.RequiredKill is not null)
                .Select(r => new KeyValuePair<MonsterDefinition, bool>(r.RequiredKill!, false))
                .Distinct());
    }

    /// <summary>
    /// Registers that a monster of the given definition has been killed.
    /// </summary>
    /// <param name="definition">The definition of the killed monster.</param>
    public void RegisterKill(MonsterDefinition definition)
    {
        this._rewardRelatedKills.TryUpdate(definition, true, false);
    }

    /// <summary>
    /// Gives the rewards to the player.
    /// </summary>
    /// <param name="player">The player who should receive the rewards.</param>
    /// <param name="rank">The rank of the player in the current game.</param>
    /// <param name="rewardFilter">
    /// An optional filter which selects the rewards to give, for games which hand out their rewards
    /// in more than one step. When it's <c>null</c>, every applying reward is given.
    /// </param>
    /// <returns>The bonus score, the given money and the given experience.</returns>
    public async Task<(int BonusScore, int GivenMoney, int GivenExperience)> GiveRewardsAndGetBonusScoreAsync(Player player, int rank, Func<MiniGameReward, bool>? rewardFilter = null)
    {
        if (player.Account?.IsBot == true)
        {
            return (0, 0, 0);
        }

        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            int bonusScore = 0;
            int givenMoney = 0;
            long givenExperience = 0;
            var rewards = this._definition.Rewards
                .Where(r => rewardFilter?.Invoke(r) is not false)
                .Where(r => this.DoesRewardApply(player, rank, r));
            foreach (var reward in rewards)
            {
                if (!this._given.TryAdd((player, reward), 0))
                {
                    this._logger.LogWarning("{Owner}: reward {Reward} was already given to {Player} in this game; it isn't given again.", this._owner, reward, player.Name);
                    continue;
                }

                var result = await this.GiveRewardAsync(player, reward).ConfigureAwait(false);
                bonusScore += result.BonusScore;
                givenMoney += result.GivenMoney;
                givenExperience += result.GivenExperience;
            }

            return (bonusScore, givenMoney, (int)Math.Min(givenExperience, int.MaxValue));
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Gives a winner the Zen and the drawn item of a prize bag.
    /// </summary>
    /// <param name="player">The winner.</param>
    /// <param name="prize">The prize bag.</param>
    public async ValueTask GivePrizeAsync(Player player, PrizeBag prize)
    {
        if (player.Account?.IsBot == true)
        {
            return;
        }

        await player.RunPersistenceExclusiveAsync(async () =>
        {
            await GiveMoneyAsync(player, DifficultyPlugIn.GetEventZen(this._gameContext, prize.Zen)).ConfigureAwait(false);
            var randomizer = Rand.GetRandomizer();
            if (prize.Draw(this._gameContext.Configuration, randomizer) is not { } item)
            {
                return;
            }

            PlugIns.FixedItemOptions.FixedItemOptionsPlugIn.ApplyToItems(this._gameContext, [item], "box_event", null, randomizer);
            if (await this.GiveItemAsync(player, item, false).ConfigureAwait(false))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.PrizeOnTheGround)).ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves the ranking of this game.
    /// </summary>
    /// <param name="scoreEntries">The entries of the ranking.</param>
    public async ValueTask SaveRankingAsync(IEnumerable<(int Rank, Character Character, int Score)> scoreEntries)
    {
        if (!this._definition.SaveRankingStatistics)
        {
            return;
        }

        try
        {
            using var context = this._gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(MiniGameRankingEntry), false, this._gameContext.Configuration);
            var instanceId = GuidV7.NewGuid();
            var timestamp = DateTime.UtcNow;
            foreach (var score in scoreEntries)
            {
                if (this._gameContext.GetPlayerByCharacterName(score.Character.Name)?.Account?.IsBot == true)
                {
                    continue;
                }

                var entry = context.CreateNew<MiniGameRankingEntry>();
                entry.GameInstanceId = instanceId;
                entry.Rank = score.Rank;
                entry.Score = score.Score;
                entry.Character = score.Character;
                entry.MiniGame = this._definition;
                entry.Timestamp = timestamp;

                // todo: Consider "winning", too. E.g. in Chaos Castle a player which died last, might not be the winner, but is saved with rank 1.
            }

            await context.SaveChangesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            this._logger.LogError(ex, "{context}: Error while saving mini game ranking: {ex}", this._owner, ex);
        }
    }

    /// <summary>
    /// When the whole amount doesn't fit, the player gets as much as fits up to the maximum inventory money.
    /// The score table shows what was actually paid.
    /// </summary>
    private static async ValueTask<int> GiveMoneyAsync(Player player, int amount)
    {
        var maximumMoney = player.GameContext.Configuration?.MaximumInventoryMoney ?? int.MaxValue;
        var paidMoney = (int)Math.Clamp((long)maximumMoney - player.Money, 0, Math.Max(0, amount));
        if (paidMoney > 0 && !player.TryAddMoney(paidMoney))
        {
            paidMoney = 0;
        }

        if (paidMoney < amount)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AwardMoneyFailByFullInventory)).ConfigureAwait(false);
        }

        return paidMoney;
    }

    private async ValueTask<(int BonusScore, int GivenMoney, long GivenExperience)> GiveRewardAsync(Player player, MiniGameReward reward)
    {
        switch (reward.RewardType)
        {
            case MiniGameRewardType.Experience:
                // Times the server's experience rate, and master experience at the maximum level, as in the classic
                // events; it was the plain amount, and lost at the maximum level.
                return (0, 0, await player.AddRewardExperienceAsync(reward.RewardAmount).ConfigureAwait(false));
            case MiniGameRewardType.ExperiencePerRemainingSeconds:
                var seconds = (int)this._remainingTimeProvider().TotalSeconds;
                if (seconds > 0)
                {
                    return (0, 0, await player.AddRewardExperienceAsync((long)seconds * reward.RewardAmount).ConfigureAwait(false));
                }

                break;
            case MiniGameRewardType.Money:
                return (0, await GiveMoneyAsync(player, DifficultyPlugIn.GetEventZen(this._gameContext, reward.RewardAmount)).ConfigureAwait(false), 0);
            case MiniGameRewardType.Item:
                await this.GiveItemRewardAsync(player, reward).ConfigureAwait(false);
                break;
            case MiniGameRewardType.ItemDrop:
                await this.GiveItemRewardAsync(player, reward, true).ConfigureAwait(false);
                break;
            case MiniGameRewardType.Score:
                return (reward.RewardAmount, 0, 0);
            case MiniGameRewardType.Undefined:
                this._logger.LogWarning($"Undefined reward type in {reward.GetId()}");
                break;
            default:
                this._logger.LogError($"Reward type {reward.RewardType} in {reward.GetId()} is not implemented!");
                throw new NotImplementedException($"Reward type {reward.RewardType} is not implemented");
        }

        return (0, 0, 0);
    }

    private async ValueTask GiveItemRewardAsync(Player player, MiniGameReward reward, bool drop = false)
    {
        if (reward.ItemReward is null)
        {
            this._logger.LogWarning("{context}: Item reward is not set in {reward}", this._owner, reward.GetId());
            return;
        }

        for (int i = 0; i < reward.RewardAmount; i++)
        {
            if (reward.ItemReward.Chance < 1
                && reward.ItemReward.Chance != 0 // If we don't add a chance (legacy), we assume that it's 1.
                && !Rand.NextRandomBool(reward.ItemReward.Chance))
            {
                this._logger.LogDebug("{context}: No item has been generated by reward {reward} for player {player} due to missed chance ({reward.ItemReward.Chance}).", this._owner, reward.GetId(), player, reward.ItemReward.Chance);
                continue;
            }

            var item = this._dropGeneratorProvider().GenerateItemDrop(reward.ItemReward);
            if (item is null || item.Definition is { IsActive: false })
            {
                this._logger.LogDebug("{context}: No active item has been generated by reward {reward} for player {player}.", this._owner, reward.GetId(), player);
                return;
            }

            await this.GiveItemAsync(player, item, drop).ConfigureAwait(false);
        }
    }

    /// <summary>Gives an item: into the bag, else (Season 9) into the Gremory Case, else on the ground next to the player.</summary>
    /// <returns><c>true</c>, if it lies on the ground.</returns>
    private async ValueTask<bool> GiveItemAsync(Player player, Item item, bool drop)
    {
        var activity = PlugIns.ActivityLog.ActivityLogPlugIn.Get(player.GameContext);
        if (activity?.IsEnabled == true)
        {
            item.EnsureSerial();
        }

        if (!drop && player.Inventory is { } inventory
            && inventory.CheckInvSpace(item) is { } slot
            && await inventory.AddItemAsync(slot, item).ConfigureAwait(false))
        {
            var inventoryItem = inventory.GetItem(slot)!;
            activity?.RecordGrant(player, inventoryItem, "MiniGame");
            ItemTraceHelper.RecordOrigin(inventoryItem, HNMO.Interfaces.ItemOriginKinds.MiniGame, this._owner.ToString() ?? "MiniGame", player);
            await player.InvokeViewPlugInAsync<IItemAppearPlugIn>(view => view.ItemAppearAsync(inventoryItem)).ConfigureAwait(false);
            return false;
        }

        // Season 9: an item reward which doesn't fit in the bag waits in the character's Gremory Case instead of
        // lying on the ground. A reward meant to be dropped (ItemDrop) is still dropped.
        if (!drop && GremoryCaseService.KeepsMiniGameRewards)
        {
            var stored = await GremoryCaseService.AddForCharacterAsync(player, item, GremoryCaseService.SourceOf(this._definition.Type), GremoryCaseService.EventRewardExpiryDays).ConfigureAwait(false);
            if (stored.Added)
            {
                this._logger.LogDebug("{context}: Reward {item} for {player} didn't fit in the bag; it waits in the Gremory Case.", this._owner, item, player);
                return false;
            }

            if (stored.Uncertain)
            {
                // It may be in the case already: dropping it too could give it twice. The host checks the log.
                this._logger.LogError("{context}: Reward {item} for {player} may or may not be in the Gremory Case (reward {reward}); it wasn't dropped. The host should check it.", this._owner, item, player.Name, stored.Id);
                return false;
            }
        }

        var droppedItem = new DroppedItem(item, player.RandomPosition, this._map, player, player.GetAsEnumerable());
        this._logger.LogDebug("{context}: Reward {item} for {player} has been dropped by players coordinates {position}.", this._owner, item, player, player.Position);
        await this._map.AddAsync(droppedItem).ConfigureAwait(false);
        activity?.RecordGrant(player, item, "MiniGame");
        ItemTraceHelper.RecordOrigin(item, HNMO.Interfaces.ItemOriginKinds.MiniGame, this._owner.ToString() ?? "MiniGame", player);
        return true;
    }

    private bool DoesRewardApply(Player player, int playerRank, MiniGameReward reward)
    {
        var winner = this._winnerProvider();
        if (reward.Rank is not null && reward.Rank != playerRank)
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.Alive) && (!player.IsAlive || player.CurrentMap != this._map))
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.Dead) && (player.IsAlive && player.CurrentMap == this._map))
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.WinnerExists) && winner is null)
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.WinnerNotExists) && winner is not null)
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.Winner) && !this._isWinner(player))
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.Loser) && IsWinnerOrInWinningParty())
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.WinningParty) && !this._isInWinningParty(player))
        {
            return false;
        }

        if (reward.RequiredSuccess.HasFlag(MiniGameSuccessFlags.WinnerOrInWinningParty) && !IsWinnerOrInWinningParty())
        {
            return false;
        }

        if (reward.RequiredKill is { } requiredKill
            && (!this._rewardRelatedKills.TryGetValue(requiredKill, out var killed)
                || !killed))
        {
            return false;
        }

        return true;

        bool IsWinnerOrInWinningParty() => this._isWinner(player) || this._isInWinningParty(player);
    }

    private sealed class GivenRewardComparer : IEqualityComparer<(Player Player, MiniGameReward Reward)>
    {
        public static readonly GivenRewardComparer Instance = new();

        public bool Equals((Player Player, MiniGameReward Reward) x, (Player Player, MiniGameReward Reward) y)
            => ReferenceEquals(x.Player, y.Player) && ReferenceEquals(x.Reward, y.Reward);

        public int GetHashCode((Player Player, MiniGameReward Reward) obj)
            => HashCode.Combine(System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Player), System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj.Reward));
    }
}
