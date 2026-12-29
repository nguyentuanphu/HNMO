// <copyright file="MiniGameRewards.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Inventory;
using Microsoft.Extensions.Logging;

/// <summary>Gives the rewards of a mini game after its end.</summary>
/// <param name="game">The game.</param>
/// <param name="gameContext">The running game.</param>
/// <param name="winner">Who has won, if somebody has.</param>
/// <param name="remainingTime">The time which was left at the end.</param>
/// <param name="kills">The kinds of monsters which were killed.</param>
/// <param name="random">The random source; by default the static one.</param>
/// <param name="winningTeam">Everybody who has won together, if that isn't the party of the winner.</param>
public sealed class MiniGameRewards(MiniGameContext game, IGameContext gameContext, Player? winner, TimeSpan remainingTime, IReadOnlySet<MonsterDefinition> kills, IRandomizer? random = null, IReadOnlyCollection<Player>? winningTeam = null)
{
    /// <summary>The number of days for which the case for rewards keeps an item.</summary>
    public const int DaysInCase = 7;

    private const byte DropDistance = 1;

    private readonly ILogger _logger = gameContext.LoggerFactory.CreateLogger<MiniGameRewards>();
    private readonly IRandomizer _random = random ?? Rand.GetRandomizer();
    private readonly DropGeneratorSource _generators = new(random);

    /// <summary>Gets what a player has achieved.</summary>
    /// <param name="player">The player.</param>
    /// <returns>All flags which are true.</returns>
    public MiniGameSuccessFlags GetSuccess(Player player)
    {
        var isWinner = winningTeam?.Contains(player) ?? (winner is not null && winner == player);
        var isInParty = winningTeam is null ? winner?.Party is { } party && party == player.Party : isWinner;
        return (isWinner ? MiniGameSuccessFlags.Winner : MiniGameSuccessFlags.None)
            | (isInParty ? MiniGameSuccessFlags.WinningParty : MiniGameSuccessFlags.None)
            | (isWinner || isInParty ? MiniGameSuccessFlags.WinnerOrInWinningParty : MiniGameSuccessFlags.Loser)
            | (player.IsAlive && player.CurrentMap == game.Map ? MiniGameSuccessFlags.Alive : MiniGameSuccessFlags.Dead)
            | (winner is null ? MiniGameSuccessFlags.WinnerNotExists : MiniGameSuccessFlags.WinnerExists);
    }

    /// <summary>Gives a player all rewards which fit.</summary>
    /// <param name="player">The player.</param>
    /// <param name="rank">The rank, beginning with 1.</param>
    /// <param name="score">The score before the rewards.</param>
    /// <param name="isWanted">Says which types it gives now; by default all.</param>
    /// <returns>The result.</returns>
    /// <remarks>
    /// The experience of the result is the one of the first row for this rank, also if the player doesn't get it.
    /// Unconfirmed: a necessary monster counts for everybody, whoever has killed it.
    /// </remarks>
    public async ValueTask<MiniGameScore> GiveAsync(Player player, int rank, int score, Func<MiniGameRewardType, bool>? isWanted = null)
    {
        var money = 0;
        var success = this.GetSuccess(player);
        var rewards = game.Definition.Rewards.Where(x => (x.Rank is null || x.Rank == rank) && isWanted?.Invoke(x.RewardType) is not false).ToList();
        foreach (var reward in rewards.Where(x => success.HasFlag(x.RequiredSuccess) && (x.RequiredKill is not { } monster || kills.Contains(monster))))
        {
            try
            {
                switch (reward.RewardType)
                {
                    case MiniGameRewardType.Score:
                        score += reward.RewardAmount;
                        break;
                    case MiniGameRewardType.Money:
                        money += await GiveMoneyAsync(player, reward.RewardAmount).ConfigureAwait(false);
                        break;
                    case MiniGameRewardType.Experience:
                        await this.GiveExperienceAsync(player, reward.RewardAmount).ConfigureAwait(false);
                        break;
                    case MiniGameRewardType.ExperiencePerRemainingSeconds:
                        await this.GiveExperienceAsync(player, (long)reward.RewardAmount * (int)remainingTime.TotalSeconds).ConfigureAwait(false);
                        break;
                    case MiniGameRewardType.Item or MiniGameRewardType.ItemDrop:
                        await this.GiveItemsAsync(player, reward).ConfigureAwait(false);
                        break;
                    default:
                        this._logger.LogWarning("The mini game {Type} has a reward of the unknown type {Reward}.", game.Definition.Type, reward.RewardType);
                        break;
                }
            }
#pragma warning disable CA1031 // The others still get theirs.
            catch (Exception exception)
#pragma warning restore CA1031
            {
                this._logger.LogError(exception, "The player {Player} can't get the reward {Reward}.", player, reward);
            }
        }

        return new(player, rank, score, rewards.FirstOrDefault(x => x.RewardType == MiniGameRewardType.Experience)?.RewardAmount ?? 0, money);
    }

    /// <summary>Gives a player experience, raised by the rate of the server.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="player">The player.</param>
    /// <param name="amount">The amount before the rate. A rate of 0 or less counts as 1.</param>
    /// <returns>The task.</returns>
    internal static ValueTask GiveExperienceAsync(IGameContext gameContext, Player player, long amount)
    {
        var rate = gameContext.ExperienceRates.Of(player.IsGainingMasterExperience is true);
        return amount > 0 ? player.AddExperienceAsync((int)Math.Clamp(amount * (double)(rate > 0 ? rate : 1), 0, int.MaxValue)) : default;
    }

    private static ValueTask<int> GiveMoneyAsync(Player player, int amount) => player.RunPersistenceExclusiveAsync(() =>
    {
        var paid = (int)Math.Clamp((long)player.MaximumMoney - player.Money, 0, Math.Max(0, amount));
        if (paid > 0 && !player.TryAddMoney(paid))
        {
            paid = 0;
        }

        if (paid < amount)
        {
            player.ShowMessage(() => PlayerMessage.AwardMoneyFailByFullInventory);
        }

        return new ValueTask<int>(paid);
    });

    private ValueTask GiveExperienceAsync(Player player, long amount) => GiveExperienceAsync(gameContext, player, amount);

    private async ValueTask GiveItemsAsync(Player player, MiniGameReward reward)
    {
        if (reward.ItemReward is not { } stored)
        {
            this._logger.LogWarning("The mini game {Type} has a reward without its item.", game.Definition.Type);
            return;
        }

        var catalog = gameContext.DropCatalog;
        var group = catalog.GetGroup(stored);
        for (var i = 0; i < reward.RewardAmount; i++)
        {
            // Old configurations have no chance where the item is certain.
            if (stored.Chance is > 0 and < 1 && !this._random.NextRandomBool(stored.Chance))
            {
                continue;
            }

            if (this._generators.Get(catalog).GenerateItem(group) is { } drop)
            {
                await this.GiveItemAsync(player, catalog.CreateItem(drop), reward.RewardType == MiniGameRewardType.ItemDrop).ConfigureAwait(false);
            }
        }
    }

    private async ValueTask GiveItemAsync(Player player, TemporaryItem item, bool isDropped)
    {
        if (!isDropped && await player.RunPersistenceExclusiveAsync(() => this.TryKeepAsync(player, item)).ConfigureAwait(false))
        {
            return;
        }

        var place = game.Map.Terrain.GetRandomCoordinate(player.Position, DropDistance, random);
        await game.Map.TryAddDropAsync(new DroppedItem(item, place, game.Map, gameContext.Configuration.ItemDropDuration, [player], gameContext.Clock)).ConfigureAwait(false);
    }

    private async ValueTask<bool> TryKeepAsync(Player player, TemporaryItem values)
    {
        if (player.Inventory is { } inventory && inventory.CheckInvSpace(values) is not null)
        {
            var item = player.CreateStoredItem(values);
            if (await inventory.AddItemAsync(item).ConfigureAwait(false))
            {
                player.Show<IItemAppearPlugIn>(x => x.ItemAppearAsync(item));
                ItemExpirySender.QueueItemExpiry(player, item);
                return true;
            }

            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);
        }

        var result = await gameContext.MiniGameRules.KeepRewardAsync(player, values, game.Definition.Type, DaysInCase).ConfigureAwait(false);
        if (result == RewardCaseResult.Uncertain)
        {
            // It may be there. A second one on the ground would double it.
            this._logger.LogError("It's not certain whether the case for rewards of the player {Player} has the item {Item}.", player, values);
        }

        return result != RewardCaseResult.Refused;
    }
}
