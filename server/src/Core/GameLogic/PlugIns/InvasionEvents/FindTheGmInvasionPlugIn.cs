// <copyright file="FindTheGmInvasionPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.InvasionEvents;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.NPC;

/// <summary>Spawns the hidden GameMaster NPC on a schedule and rewards the first distinct accounts that talk to it.</summary>
[Guid("F18C42A9-65E1-4B3D-A790-8E2D61C4F902")]
[PlugIn]
[Display(Name = nameof(PlugInResources.FindTheGmInvasionPlugIn_Name), Description = nameof(PlugInResources.FindTheGmInvasionPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class FindTheGmInvasionPlugIn : BaseInvasionPlugIn<FindTheGmConfiguration>, IPlayerTalkToNpcPlugIn, IDisabledByDefault
{
    private const ushort GameMasterNpcNumber = 378;
    private const string SectionKey = "timetable";

    private readonly SemaphoreSlim _talkGate = new(1, 1);
    private readonly ConditionalWeakTable<InvasionGameServerState, RunWinnersState> _runWinners = [];

    /// <summary>Initializes a new instance of the <see cref="FindTheGmInvasionPlugIn"/> class.</summary>
    public FindTheGmInvasionPlugIn()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="FindTheGmInvasionPlugIn"/> class with its own random source.</summary>
    /// <param name="random">The random source.</param>
    public FindTheGmInvasionPlugIn(IRandomizer random)
        : base(random)
    {
    }

    /// <summary>Gets or sets the shared state store; defaults to <see cref="FileHnmoStateStore.Instance"/>.</summary>
    internal IHnmoStateStore StateStore { get; set; } = FileHnmoStateStore.Instance;

    /// <inheritdoc />
    public override object CreateDefaultConfig() => FindTheGmConfiguration.Default;

    /// <inheritdoc />
    public async ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
    {
        if (eventArgs.HasBeenHandled || npc.Definition.Number != GameMasterNpcNumber)
        {
            return;
        }

        var state = this.GetState(player.GameContext);
        if (state.State != PeriodicTaskState.Started || !state.Monsters.ContainsKey(npc))
        {
            return;
        }

        eventArgs.HasBeenHandled = true;
        if (player.Account is not { } account || string.IsNullOrWhiteSpace(account.LoginName))
        {
            return;
        }

        await this._talkGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (state.State != PeriodicTaskState.Started || !state.Monsters.ContainsKey(npc))
            {
                var ended = player.GetText("Find the GM has already finished.", "Sự kiện Tìm GM đã kết thúc.");
                player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(ended, npc));
                return;
            }

            var settings = this.Settings;
            var maxWinners = Math.Max(1, settings.MaxWinners);
            var runState = this._runWinners.GetOrCreateValue(state);
            var loginKey = account.LoginName.Trim().ToUpperInvariant();

            if (runState.WinnerAccounts.Contains(loginKey))
            {
                var duplicate = string.Format(CultureInfo.InvariantCulture, PlayerMessage.FindTheGmAlreadyWon);
                player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(duplicate, npc));
                return;
            }

            if (runState.WinnerAccounts.Count >= maxWinners)
            {
                var finished = string.Format(CultureInfo.InvariantCulture, PlayerMessage.FindTheGmAlreadyFinished);
                player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(finished, npc));
                return;
            }

            var rank = runState.WinnerAccounts.Count + 1;
            var runId = state.LastRunUtc.Ticks;
            var grantRef = $"findgm:{runId}:{rank}:{loginKey}";
            var requestedZen = Math.Max(0, settings.RewardZen);
            var headroom = Math.Max(0, player.GameContext.Configuration.MaximumInventoryMoney - player.Money);
            var zenToGive = Math.Min(requestedZen, headroom);
            var coinsToGive = Math.Max(0, settings.RewardCoins);

            var granted = await HnmoRewardHelper.TryGrantRewardsAsync(
                player,
                zenToGive,
                coinsToGive,
                settings.RewardCoinType,
                null,
                grantRef,
                "Find the GM").ConfigureAwait(false);
            if (!granted)
            {
                var failed = player.GetText("Could not deliver your Find the GM reward.", "Không thể trao thưởng Tìm GM lúc này.");
                player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(failed, npc));
                return;
            }

            runState.WinnerAccounts.Add(loginKey);
            this.RecordWinner(settings.FileName, state.LastRunUtc, rank, player.Name, account.LoginName.Trim(), coinsToGive, settings.RewardCoinType, zenToGive);

            var mapName = npc.CurrentMap.Definition.Name.ToString();
            var selfNotice = string.Format(
                CultureInfo.InvariantCulture,
                PlayerMessage.FindTheGmRewardReceived,
                coinsToGive,
                settings.RewardCoinType,
                zenToGive);
            player.Show<IShowMessageOfObjectPlugIn>(x => x.ShowMessageOfObjectAsync(selfNotice, npc));

            if (requestedZen > zenToGive)
            {
                var capped = string.Format(CultureInfo.InvariantCulture, PlayerMessage.FindTheGmZenCapped, requestedZen - zenToGive);
                player.ShowMessage(() => capped);
            }

            var allPlayers = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
            allPlayers.ShowMessage(() => string.Format(CultureInfo.InvariantCulture, PlayerMessage.FindTheGmWinnerBroadcast, player.Name, mapName));

            if (runState.WinnerAccounts.Count >= maxWinners && state.Monsters.TryRemove(npc, out _))
            {
                (npc as IDisposable)?.Dispose();
                await npc.CurrentMap.RemoveAsync(npc).ConfigureAwait(false);
            }
        }
        finally
        {
            this._talkGate.Release();
        }
    }

    /// <inheritdoc />
    protected override ValueTask OnPrepareAsync(InvasionGameServerState state)
    {
        if (this._runWinners.TryGetValue(state, out var existing))
        {
            existing.WinnerAccounts.Clear();
        }

        return base.OnPrepareAsync(state);
    }

    /// <inheritdoc />
    protected override bool CanPrepareMonster(IGameContext context, ushort monsterId)
    {
        if (context.Configuration.Monsters.FirstOrDefault(x => x.Number == monsterId) is { } configured)
        {
            return configured.IsActive;
        }

        return monsterId == GameMasterNpcNumber;
    }

    /// <inheritdoc />
    protected override MonsterDefinition? ResolveMonsterDefinition(IGameContext context, ushort monsterId)
    {
        if (base.ResolveMonsterDefinition(context, monsterId) is { } existing)
        {
            return existing;
        }

        if (monsterId != GameMasterNpcNumber)
        {
            return null;
        }

        return new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Id = Guid.NewGuid(),
            Number = (short)GameMasterNpcNumber,
            Designation = "GameMaster",
            IsActive = true,
            ObjectKind = NpcObjectKind.PassiveNpc,
        };
    }

    private void RecordWinner(string? fileName, DateTime runUtc, int rank, string characterName, string accountLogin, int coins, CashShopCoinType coinType, int zen)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return;
        }

        this.StateStore.Update<FindTheGmStoreState>(fileName, SectionKey, current =>
        {
            var next = current ?? new();
            next.FindTheGmWinners.Add(new FindTheGmWinnerRecord(runUtc, rank, characterName, accountLogin, coins, coinType, zen));
            const int maxKept = 100;
            if (next.FindTheGmWinners.Count > maxKept)
            {
                next.FindTheGmWinners.RemoveRange(0, next.FindTheGmWinners.Count - maxKept);
            }

            return next;
        });
    }

    private sealed class RunWinnersState
    {
        public HashSet<string> WinnerAccounts { get; } = new(StringComparer.Ordinal);
    }

    private sealed class FindTheGmStoreState
    {
        public List<FindTheGmWinnerRecord> FindTheGmWinners { get; set; } = [];
    }

    private sealed record FindTheGmWinnerRecord(DateTime RunUtc, int Rank, string CharacterName, string AccountLogin, int Coins, CashShopCoinType CoinType, int Zen);
}
