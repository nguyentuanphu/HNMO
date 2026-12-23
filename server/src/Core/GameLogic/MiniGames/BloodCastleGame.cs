// <copyright file="BloodCastleGame.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.MiniGames;

/// <summary>A blood castle: the players open the gate, destroy the statue and bring its weapon back to the archangel.</summary>
/// <param name="definition">What it is.</param>
/// <param name="gameContext">The running game.</param>
/// <remarks>
/// Unconfirmed: the counted monsters are those which were killed for the next change; without a next change there are none.
/// Unconfirmed: the result is a success for the winner and its party.
/// </remarks>
public class BloodCastleGame(MiniGameDefinition definition, GameContext gameContext) : ScoredMiniGame(definition, gameContext)
{
    /// <summary>The number of the archangel.</summary>
    public const short ArchangelNumber = 232;

    private const short GateNumber = 131;
    private const short StatueNumber = 132;
    private const byte WeaponGroup = 13;
    private const short WeaponNumber = 19;
    private const int WeaponKinds = 3;
    private const byte DialogCategory = 1;
    private const byte ThanksDialog = 0x17;

    private static readonly TimeSpan StateInterval = TimeSpan.FromSeconds(1);

    private volatile bool _isGateDestroyed;
    private Player? _winner;

    /// <inheritdoc />
    public override Player? Winner => Volatile.Read(ref this._winner);

    /// <summary>Gives the weapon to the archangel. Whoever does so first wins.</summary>
    /// <param name="player">The player. It's called in its turn of the persistence.</param>
    /// <returns><c>false</c> if the player has no weapon, or if the game is already over.</returns>
    public async ValueTask<bool> TryHandOverAsync(Player player)
    {
        if (!this.IsEventRunning
            || player.CurrentMiniGame != this
            || this.Winner is not null
            || this.FindQuestItem(player) is not { } weapon
            || !await player.TryUseUpAsync(weapon).ConfigureAwait(false)
            || Interlocked.CompareExchange(ref this._winner, player, null) is not null)
        {
            return false;
        }

        player.Show<IShowDialogPlugIn>(x => x.ShowDialogAsync(DialogCategory, ThanksDialog));
        this.FinishEvent();
        return true;
    }

    /// <inheritdoc />
    internal override bool IsQuestItem(Item item) => item.Definition is { Group: WeaponGroup, Number: WeaponNumber };

    /// <inheritdoc />
    internal override void OnItemTaken(Player player, Item item)
    {
        if (this.IsEventRunning && this.IsQuestItem(item))
        {
            this.ShowGoldenMessage(string.Format(PlayerMessage.Culture, PlayerMessage.BloodCastleArchangelAquiredMessageFormat, player.Name));
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        await base.OnGameStartAsync(players).ConfigureAwait(false);
        this.ShowState(BloodCastleStatus.Started);
        _ = BackgroundWork.StartAsync(this.ShowStatesAsync);
    }

    /// <inheritdoc />
    protected override async ValueTask OnKilledAsync(IAttackable killed, DeathInformation death)
    {
        await base.OnKilledAsync(killed, death).ConfigureAwait(false);
        switch (killed)
        {
            case Player player:
                await this.TakeQuestItemsAsync(player, player.Position).ConfigureAwait(false);
                break;
            case NonPlayerCharacter { Definition.Number: GateNumber }:
                this._isGateDestroyed = true;
                break;
            case NonPlayerCharacter { Definition.Number: StatueNumber }:
                this.ShowGoldenMessage(PlayerMessage.BloodCastleCrystalStatusDestroyed);
                await this.DropWeaponAsync(killed).ConfigureAwait(false);
                break;
            default:
                break;
        }
    }

    /// <inheritdoc />
    protected override void OnPlayerRemoved(Player player)
    {
        base.OnPlayerRemoved(player);
        this.ShowState(player, BloodCastleStatus.Ended);
    }

    /// <inheritdoc />
    protected override ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        this.ShowState(BloodCastleStatus.Ended);
        return base.GameEndedAsync(finishers);
    }

    /// <inheritdoc />
    protected override void ShowScores(IReadOnlyList<MiniGameScore> scores)
    {
        var winner = this.Winner;
        foreach (var score in scores)
        {
            var isSuccess = winner is not null && (winner == score.Player || (winner.Party is { } party && party == score.Player.Party));
            score.Player.Show<IBloodCastleScoreTableViewPlugin>(x => x.ShowScoreTableAsync(isSuccess, score.Player.Name, score.Score, score.ShownExperience, score.Money));
        }
    }

    private async Task ShowStatesAsync()
    {
        try
        {
            while (true)
            {
                await this.GameContext.Clock.Delay(StateInterval, this.GameEndedToken).ConfigureAwait(false);
                this.ShowState(this._isGateDestroyed ? BloodCastleStatus.GateDestroyed : BloodCastleStatus.GateNotDestroyed);
            }
        }
        catch (OperationCanceledException)
        {
            // The game has ended.
        }
    }

    private void ShowState(BloodCastleStatus status)
    {
        foreach (var player in this.Players)
        {
            this.ShowState(player, status);
        }
    }

    private void ShowState(Player player, BloodCastleStatus status)
    {
        var time = this.RemainingTime;
        var necessary = this.NecessaryKills;
        var killed = necessary - this.MissingKills;
        var owner = this.Players.FirstOrDefault(x => this.FindQuestItem(x) is not null);
        var item = owner is null ? null : this.FindQuestItem(owner);
        player.Show<IBloodCastleStateViewPlugin>(x => x.UpdateStateAsync(status, time, necessary, killed, item is null ? null : owner, item));
    }

    /// <summary>Lets one of the weapons fall to the ground: a sword, a crossbow or a staff.</summary>
    private async ValueTask DropWeaponAsync(IAttackable statue)
    {
        if (this.GameContext.Configuration.Items.FirstOrDefault(x => x is { Group: WeaponGroup, Number: WeaponNumber }) is not { } weapon)
        {
            throw new InvalidOperationException("The weapon of the archangel isn't configured.");
        }

        var item = new TemporaryItem { Definition = weapon, Level = (byte)Rand.NextInt(0, WeaponKinds), Durability = 1 };
        await this.DropAsync(item, statue.Position).ConfigureAwait(false);
    }
}
