// <copyright file="ArcaBattleSession.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Views;
using HNMO.Pathfinding;

/// <summary>
/// Connects <see cref="ArcaBattleEngine"/> to the live game: NPC registration, battle map entry,
/// player score broadcasts, and exactly-once winner reward payout.
/// </summary>
public sealed class ArcaBattleSession
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, string> _playerGuilds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Player> _enteredPlayers = new(StringComparer.OrdinalIgnoreCase);
    private int _rewardsGranted;

    /// <summary>Gets the underlying battle engine.</summary>
    public ArcaBattleEngine Engine { get; } = new();

    /// <summary>Gets the current phase.</summary>
    public ArcaBattlePhase Phase => this.Engine.Phase;

    /// <summary>Gets a value indicating whether winner rewards have already been granted.</summary>
    public bool RewardsGranted => Volatile.Read(ref this._rewardsGranted) != 0;

    /// <summary>Opens registration and clears prior participants and reward state.</summary>
    /// <param name="duration">Battle duration.</param>
    public void OpenRegistration(TimeSpan? duration = null)
    {
        lock (this._gate)
        {
            this._playerGuilds.Clear();
            this._enteredPlayers.Clear();
            Volatile.Write(ref this._rewardsGranted, 0);
            this.Engine.OpenRegistration(duration);
        }
    }

    /// <summary>Registers a player at the Arca Battle NPC.</summary>
    /// <param name="player">The player.</param>
    /// <param name="guildName">The player's guild name.</param>
    /// <returns><c>true</c> if registered; otherwise <c>false</c>.</returns>
    public bool TryRegisterPlayer(Player player, string guildName)
    {
        var charName = player.SelectedCharacter?.Name;
        if (string.IsNullOrWhiteSpace(charName) || string.IsNullOrWhiteSpace(guildName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (!this.Engine.TryRegister(guildName, charName))
            {
                return false;
            }

            this._playerGuilds[charName] = guildName;
            return true;
        }
    }

    /// <summary>Starts the battle.</summary>
    /// <param name="nowUtc">Start time in UTC.</param>
    /// <returns><c>true</c> if started.</returns>
    public bool TryStartBattle(DateTime nowUtc) => this.Engine.TryStartBattle(nowUtc);

    /// <summary>Enters a registered player onto the battle map once the battle has started.</summary>
    /// <param name="player">The player.</param>
    /// <param name="battleMap">The destination battle map.</param>
    /// <param name="spawnPoint">The spawn tile on <paramref name="battleMap"/>.</param>
    /// <returns><c>true</c> if the player entered the map.</returns>
    public async ValueTask<bool> TryEnterBattleMapAsync(Player player, GameMap battleMap, Point spawnPoint)
    {
        var charName = player.SelectedCharacter?.Name;
        if (string.IsNullOrWhiteSpace(charName))
        {
            return false;
        }

        lock (this._gate)
        {
            if (this.Engine.Phase != ArcaBattlePhase.Battle || !this._playerGuilds.ContainsKey(charName))
            {
                return false;
            }

            this._enteredPlayers[charName] = player;
        }

        if (player.CurrentMap != battleMap)
        {
            await player.WarpToAsync(new ExitGate
            {
                Map = battleMap.Definition,
                X1 = spawnPoint.X,
                X2 = spawnPoint.X,
                Y1 = spawnPoint.Y,
                Y2 = spawnPoint.Y,
            }).ConfigureAwait(false);
        }
        else
        {
            await battleMap.MoveAsync(player, spawnPoint, Views.World.MoveType.Instant).ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Formats current guild scores for display to players.</summary>
    /// <returns>Human-readable score summary string.</returns>
    public string FormatScoresMessage()
    {
        lock (this._gate)
        {
            var guilds = this._playerGuilds.Values
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(g => (Guild: g, Score: this.Engine.Scoreboard.GetScore(g)))
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Guild, StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (guilds.Count == 0)
            {
                return "Arca Battle: no guilds registered.";
            }

            return "Arca Battle Scores: " + string.Join(" | ", guilds.Select(x => $"{x.Guild}: {x.Score}"));
        }
    }

    /// <summary>Sends the formatted score summary to all players who entered the battle.</summary>
    /// <returns>Number of players notified.</returns>
    public int BroadcastScores()
    {
        Player[] recipients;
        var message = this.FormatScoresMessage();
        lock (this._gate)
        {
            recipients = [.. this._enteredPlayers.Values];
        }

        for (var i = 0; i < recipients.Length; i++)
        {
            var p = recipients[i];
            p.Show<IShowMessagePlugIn>(v => v.ShowMessageAsync(message, Interfaces.MessageType.GoldenCenter));
        }

        return recipients.Length;
    }

    /// <summary>Grants rewards to all entered members of the winning guild exactly once.</summary>
    /// <param name="grantReward">Callback invoked once per winning participant with the player and final winning score.</param>
    /// <returns>Number of winners rewarded (0 if already rewarded, no winner, or battle not ended).</returns>
    public async ValueTask<int> TryGrantWinnerRewardsOnceAsync(Func<Player, int, ValueTask> grantReward)
    {
        ArgumentNullException.ThrowIfNull(grantReward);

        List<Player> winners;
        int winnerScore;
        lock (this._gate)
        {
            if (this.Engine.Phase != ArcaBattlePhase.Ended
                || this.Engine.LastResult is not { WinnerGuild: { } winnerGuild, WinnerScore: var score })
            {
                return 0;
            }

            if (Interlocked.CompareExchange(ref this._rewardsGranted, 1, 0) != 0)
            {
                return 0;
            }

            winnerScore = score;
            winners = [];
            foreach (var (charName, player) in this._enteredPlayers)
            {
                if (this._playerGuilds.TryGetValue(charName, out var guild)
                    && string.Equals(guild, winnerGuild, StringComparison.OrdinalIgnoreCase))
                {
                    winners.Add(player);
                }
            }
        }

        for (var i = 0; i < winners.Count; i++)
        {
            await grantReward(winners[i], winnerScore).ConfigureAwait(false);
        }

        return winners.Count;
    }

    /// <summary>Resets the session back to idle.</summary>
    public void Reset()
    {
        lock (this._gate)
        {
            this._playerGuilds.Clear();
            this._enteredPlayers.Clear();
            Volatile.Write(ref this._rewardsGranted, 0);
            this.Engine.Reset();
        }
    }
}
