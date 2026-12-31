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
/// The result is a success for everybody as soon as there is a winner.
/// Unconfirmed: after a victory the archangel says that there is a winner, not that the game is over.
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
    private const byte RefusalDialog = 0x18;
    private const byte TooLateDialog = 0x2E;

    private volatile bool _isGateDestroyed;
    private Player? _winner;

    /// <inheritdoc />
    public override Player? Winner => Volatile.Read(ref this._winner);

    /// <summary>Gives the weapon to the archangel. Whoever does so first wins.</summary>
    /// <param name="player">The player. It's called in its turn of the persistence.</param>
    /// <returns><c>false</c> if the player has no weapon, or if the game is already over.</returns>
    public async ValueTask<bool> TryHandOverAsync(Player player)
    {
        if (player.CurrentMiniGame != this)
        {
            return false;
        }

        if (this.Winner is not null)
        {
            return Answer(TooLateDialog, false);
        }

        if (!this.IsEventRunning || this.FindQuestItem(player) is not { } weapon)
        {
            return Answer(RefusalDialog, false);
        }

        // Claim the winner slot before consuming the weapon so concurrent hand-ins never lose their weapon.
        if (Interlocked.CompareExchange(ref this._winner, player, null) is not null)
        {
            return Answer(TooLateDialog, false);
        }

        var consumed = false;
        try
        {
            consumed = await player.TryUseUpAsync(weapon).ConfigureAwait(false);
        }
        finally
        {
            if (!consumed)
            {
                Interlocked.CompareExchange(ref this._winner, null, player);
            }
        }

        if (!consumed)
        {
            return Answer(RefusalDialog, false);
        }

        this.FinishEvent();
        return Answer(ThanksDialog, true);

        bool Answer(byte dialog, bool result)
        {
            player.Show<IShowDialogPlugIn>(x => x.ShowDialogAsync(DialogCategory, dialog));
            return result;
        }
    }

    /// <inheritdoc />
    internal override bool IsQuestItem(Item item) => item.Definition is { Group: WeaponGroup, Number: WeaponNumber };

    /// <inheritdoc />
    internal override void OnItemTaken(Player player, Item item)
    {
        if (this.IsEventRunning && this.IsQuestItem(item))
        {
            this.ShowGoldenMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.BloodCastleArchangelAquiredMessageFormat, player.Name, item.Definition!.Name));
        }
    }

    /// <inheritdoc />
    protected override async ValueTask OnGameStartAsync(IReadOnlyCollection<Player> players)
    {
        await base.OnGameStartAsync(players).ConfigureAwait(false);
        this.ShowState(BloodCastleStatus.Started);
        this.StartTicking(() =>
        {
            this.ShowState(this._isGateDestroyed ? BloodCastleStatus.GateDestroyed : BloodCastleStatus.GateNotDestroyed);
            return default;
        });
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
                this.ShowGoldenMessage(() => string.Format(PlayerMessage.Culture, PlayerMessage.BloodCastleCrystalStatusDestroyed, (death.Killer as Player ?? death.Killer.Owner as Player)?.Name));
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
    protected override async ValueTask GameEndedAsync(IReadOnlyCollection<Player> finishers)
    {
        this.ShowState(BloodCastleStatus.Ended);
        foreach (var player in finishers)
        {
            await this.RunLoggedAsync(() => this.TakeQuestItemsAsync(player, player.Position)).ConfigureAwait(false);
        }

        await base.GameEndedAsync(finishers).ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override void ShowScores(IReadOnlyList<MiniGameScore> scores)
    {
        foreach (var score in scores)
        {
            var isSuccess = this.Winner is not null;
            score.Player.Show<IBloodCastleScoreTableViewPlugin>(x => x.ShowScoreTableAsync(isSuccess, score.Player.Name, score.Score, score.ShownExperience, score.Money));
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
