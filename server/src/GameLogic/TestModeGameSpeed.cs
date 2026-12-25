// <copyright file="TestModeGameSpeed.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.Interfaces;

/// <summary>
/// Applies the host's test speed (<see cref="TestModeSpeedController"/>) to the game: which player and which map runs
/// faster, and by how much.
/// </summary>
/// <remarks>
/// What runs faster is the play on a map: the test players' walking and attacking, and there the normal monsters'
/// walking, attacking and respawning. Everything on the clock stays as it is: buffs, poison and other effects, recovery,
/// potion and skill cooldowns, items on the ground, item and VIP expiry, events, bosses' schedules, daily limits,
/// missions, saving.
/// A map only runs faster while nobody but the host's own test players is on it (bots don't count). As soon as a real
/// account, or a test account from another computer, stands on it, the map and the test players on it go back to normal.
/// On a server without Test mode every method returns at once.
/// The world of a bot test run is the other place which runs faster: its maps carry their own speed, and nobody else is there.
/// </remarks>
public static class TestModeGameSpeed
{
    /// <summary>The block reason while another player is on the map.</summary>
    public const string OtherPlayerOnMap = "other_player_on_map";

    /// <summary>The shortest pause between two actions of a monster: x100 must not flood the server with monster ticks.</summary>
    public static readonly TimeSpan MinimumMonsterPause = TimeSpan.FromMilliseconds(50);

    /// <summary>
    /// The shortest time a killed monster stays away. Its loot falls a second after the kill, where the monster is then:
    /// it must not have come back elsewhere before that.
    /// </summary>
    public static readonly TimeSpan MinimumRespawnDelay = TimeSpan.FromMilliseconds(1500);

    /// <summary>The shortest time a monster takes for a tile.</summary>
    public static readonly TimeSpan MinimumStepDelay = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// How long the speed checks still leave a test player alone after the speed-up ended: its client learns of the end a
    /// little later, and what it sent meanwhile is no cheating.
    /// </summary>
    private static readonly TimeSpan SpeedCheckGrace = TimeSpan.FromSeconds(6);

    private static readonly TimeSpan FastClickLogInterval = TimeSpan.FromSeconds(30);

    private static readonly ConditionalWeakTable<Player, PlayerState> PlayerStates = new();

    private static readonly ConditionalWeakTable<GameMap, MapState> MapStates = new();

    /// <summary>Gets or sets how long the look at a map's players is good for.</summary>
    internal static TimeSpan MapCheckInterval { get; set; } = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Decides what the speed-up is for a player now.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="logIfBlocked">Whether a refusal is logged as an attempt.</param>
    /// <returns>The decision.</returns>
    public static PlayerTestSpeedDecision Evaluate(Player player, bool logIfBlocked = false)
    {
        var controller = TestModeSpeedController.Default;
        var decision = controller.EvaluatePlayer(player.Account?.LoginName, IsOnHostComputer(player), logIfBlocked);
        if (!decision.Allowed)
        {
            return decision;
        }

        if ((decision.EffectiveMultiplier >= TestModeSpeedController.MinMultiplier || decision.FastClickToMove)
            && player.CurrentMap is { } map
            && !IsOnlyForHostTests(map))
        {
            decision = decision with { EffectiveMultiplier = TestModeSpeedController.OffMultiplier, FastClickToMove = false, BlockReason = OtherPlayerOnMap };
        }

        NoteUse(player, decision.EffectiveMultiplier);
        return decision;
    }

    /// <summary>
    /// Gets how much faster a player walks and attacks now.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>1 for normal speed, else 2 to 100.</returns>
    public static int GetMultiplier(Player player)
        => player.GameContext is BotTestWorld ? BotTestWorld.GetSpeed(player)
            : TestModeSpeedController.Default.IsTestModeEnabled ? Evaluate(player).EffectiveMultiplier : TestModeSpeedController.OffMultiplier;

    /// <summary>
    /// Gets how much faster the monsters of a map are now.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <returns>1 for normal speed, else 2 to 100.</returns>
    public static int GetMultiplier(GameMap? map)
    {
        if (map is { TestSpeed: > 1 })
        {
            return map.TestSpeed;
        }

        var controller = TestModeSpeedController.Default;
        if (!controller.IsTestModeEnabled || map is null)
        {
            return TestModeSpeedController.OffMultiplier;
        }

        var multiplier = controller.GetSnapshot().SpeedMultiplier;
        return multiplier >= TestModeSpeedController.MinMultiplier && IsOnlyForHostTests(map)
            ? multiplier
            : TestModeSpeedController.OffMultiplier;
    }

    /// <summary>
    /// Shortens a time of a map's monsters by its speed.
    /// </summary>
    /// <param name="map">The map.</param>
    /// <param name="normal">The normal time.</param>
    /// <param name="minimum">The shortest time (a normal time below it stays as it is).</param>
    /// <returns>The time to use.</returns>
    public static TimeSpan Scale(GameMap? map, TimeSpan normal, TimeSpan minimum)
    {
        var multiplier = GetMultiplier(map);
        if (multiplier < TestModeSpeedController.MinMultiplier || normal <= minimum)
        {
            return normal;
        }

        var scaled = normal / multiplier;
        return scaled < minimum ? minimum : scaled;
    }

    /// <summary>
    /// Whether the speed checks leave a player alone: only a test player on the host computer whose speed-up is really
    /// running, and a few seconds after it ended.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> when its walks and attacks aren't checked.</returns>
    public static bool IsExemptFromSpeedChecks(Player player)
    {
        if (!TestModeSpeedController.Default.IsTestModeEnabled)
        {
            return false;
        }

        if (GetMultiplier(player) >= TestModeSpeedController.MinMultiplier)
        {
            return true;
        }

        return PlayerStates.TryGetValue(player, out var state)
            && Volatile.Read(ref state.LastAccelerated) is var last and not 0
            && Stopwatch.GetElapsedTime(last) < SpeedCheckGrace;
    }

    /// <summary>
    /// Whether goods must not go from one player to the other: one of them is a test account which used the speed-up, the
    /// other one is a real account.
    /// </summary>
    /// <param name="one">A player.</param>
    /// <param name="other">Another player.</param>
    /// <returns><c>true</c> when they can't trade, sell or pick up each other's things.</returns>
    public static bool MustNotExchangeGoods(Player? one, Player? other)
    {
        var controller = TestModeSpeedController.Default;
        if (!controller.IsTestModeEnabled || one is null || other is null || ReferenceEquals(one, other))
        {
            return false;
        }

        var (first, second) = (one.Account?.LoginName, other.Account?.LoginName);
        return (controller.HasUsedSpeedUp(first) && !controller.IsEligibleTestAccount(second))
            || (controller.HasUsedSpeedUp(second) && !controller.IsEligibleTestAccount(first));
    }

    /// <summary>Whether the account of a character used the speed-up.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="characterName">The name of the character.</param>
    /// <returns><c>true</c> when it did.</returns>
    public static async ValueTask<bool> HasUsedSpeedUpAsync(IGameContext gameContext, string characterName)
    {
        var controller = TestModeSpeedController.Default;
        if (!controller.IsTestModeEnabled)
        {
            return false;
        }

        using var players = gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);
        var account = await players.GetAccountByCharacterNameAsync(characterName).ConfigureAwait(false);
        return controller.HasUsedSpeedUp(account?.LoginName);
    }

    /// <summary>
    /// Whether one of the players who dropped or earned something is a test account which used the speed-up.
    /// </summary>
    /// <param name="players">The dropper or the owners.</param>
    /// <returns><c>true</c> when real accounts must not get it (see <see cref="MayTake"/>).</returns>
    public static bool IsFromSpeedUp(IEnumerable<object?>? players)
    {
        var controller = TestModeSpeedController.Default;
        return controller.IsTestModeEnabled
            && players is not null
            && players.OfType<Player>().Any(player => controller.HasUsedSpeedUp(player.Account?.LoginName));
    }

    /// <summary>
    /// Whether something was earned while the speed-up was running: one of the earners plays faster now or did so a few
    /// seconds ago. What a party earns at normal speed belongs to all its members, also when one plays a test account.
    /// </summary>
    /// <param name="earners">The players who earned it.</param>
    /// <returns><c>true</c> when real accounts must not get it (see <see cref="MayTake"/>).</returns>
    public static bool IsEarnedAtSpeed(IEnumerable<object?>? earners)
        => TestModeSpeedController.Default.IsTestModeEnabled
           && earners is not null
           && earners.OfType<Player>().Any(IsExemptFromSpeedChecks);

    /// <summary>
    /// Whether something which drops on a map was earned while the speed-up was running there: one of the earners plays
    /// faster on this map now or did so a few seconds ago, even if this one has left the map since then.
    /// </summary>
    /// <param name="earners">The players who earned it.</param>
    /// <param name="map">The map where it drops.</param>
    /// <returns><c>true</c> when real accounts must not get it (see <see cref="MayTake"/>).</returns>
    public static bool IsEarnedAtSpeed(IEnumerable<object?>? earners, GameMap map)
        => TestModeSpeedController.Default.IsTestModeEnabled
           && earners is not null
           && earners.OfType<Player>().Any(player => WasFastOn(player, map)
                                                     || (player.CurrentMap == map && GetMultiplier(player) >= TestModeSpeedController.MinMultiplier));

    /// <summary>
    /// Whether a player may take something from the ground which came from the speed-up.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> for test accounts only.</returns>
    public static bool MayTake(Player player) => TestModeSpeedController.Default.IsEligibleTestAccount(player.Account?.LoginName);

    /// <summary>
    /// Tells a player why the exchange was refused (see <see cref="MustNotExchangeGoods"/>).
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The task.</returns>
    public static ValueTask ShowExchangeRefusedAsync(Player player)
        => player.ShowBlueMessageAsync(player.Culture.TwoLetterISOLanguageName == "vi"
            ? "Tài khoản thử không thể trao đổi vật phẩm với người chơi thật sau khi máy chủ này đã dùng tăng tốc."
            : "Test accounts can't exchange items with real players after the speed-up was used on this server.");

    private static bool IsOnHostComputer(Player player) => (player as IHasHostComputerOrigin)?.IsOnHostComputer is true;

    private static bool IsOnlyForHostTests(GameMap map)
    {
        var state = MapStates.GetOrCreateValue(map);
        lock (state)
        {
            if (state.CheckedAt == 0 || Stopwatch.GetElapsedTime(state.CheckedAt) >= MapCheckInterval)
            {
                state.IsOnlyForHostTests = LookAtPlayers(map);
                state.CheckedAt = Stopwatch.GetTimestamp();
            }

            return state.IsOnlyForHostTests;
        }
    }

    private static bool LookAtPlayers(GameMap map)
    {
        var controller = TestModeSpeedController.Default;
        var hasTestPlayer = false;
        foreach (var player in map.GetPlayers())
        {
            if (player.IsTemplatePlayer || BotFairnessRules.IsBot(player))
            {
                continue;
            }

            if (!controller.EvaluatePlayer(player.Account?.LoginName, IsOnHostComputer(player)).Allowed)
            {
                return false;
            }

            hasTestPlayer = true;
        }

        return hasTestPlayer;
    }

    private static bool WasFastOn(Player player, GameMap map)
        => PlayerStates.TryGetValue(player, out var state)
           && state.LastAcceleratedByMap.TryGetValue(map, out var last)
           && Stopwatch.GetElapsedTime(Volatile.Read(ref last.Value)) < SpeedCheckGrace;

    private static void NoteUse(Player player, int multiplier)
    {
        if (multiplier < TestModeSpeedController.MinMultiplier)
        {
            if (PlayerStates.TryGetValue(player, out var known))
            {
                Volatile.Write(ref known.LoggedMultiplier, multiplier);
            }

            return;
        }

        var state = PlayerStates.GetOrCreateValue(player);
        Volatile.Write(ref state.LastAccelerated, Stopwatch.GetTimestamp());
        if (player.CurrentMap is { } currentMap)
        {
            Volatile.Write(ref state.LastAcceleratedByMap.GetOrCreateValue(currentMap).Value, Stopwatch.GetTimestamp());
        }

        if (Interlocked.Exchange(ref state.LoggedMultiplier, multiplier) == multiplier)
        {
            return;
        }

        var character = player.SelectedCharacter?.Name;
        var map = player.CurrentMap?.Definition.Number;
        TestModeSpeedController.Default.RecordUse(
            player.Account?.LoginName,
            multiplier,
            fastClickToMove: false,
            $"{character} plays at test speed x{multiplier} (map {map}).",
            $"{character} đang chơi ở tốc độ thử x{multiplier} (bản đồ {map}).");
    }

    /// <summary>
    /// Whether a fast click-to-move of a player gets an entry now: clicking around must not push the host's own changes out of the list.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c> at most once in <see cref="FastClickLogInterval"/>.</returns>
    internal static bool ShouldLogFastClick(Player player)
    {
        var state = PlayerStates.GetOrCreateValue(player);
        var last = Volatile.Read(ref state.LastLoggedFastClick);
        return (last == 0 || Stopwatch.GetElapsedTime(last) >= FastClickLogInterval)
            && Interlocked.CompareExchange(ref state.LastLoggedFastClick, Stopwatch.GetTimestamp(), last) == last;
    }

    private sealed class PlayerState
    {
        public long LastLoggedFastClick;

        public long LastAccelerated;

        /// <summary>When the player was last fast on a map; a map which is gone leaves the list by itself.</summary>
        public readonly ConditionalWeakTable<GameMap, StrongBox<long>> LastAcceleratedByMap = new();

        public int LoggedMultiplier;
    }

    private sealed class MapState
    {
        public long CheckedAt { get; set; }

        public bool IsOnlyForHostTests { get; set; }
    }
}
