// <copyright file="OfflinePlayerManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Knows the characters which go on without their players, one for each account.</summary>
/// <remarks>Missing: the personal stores without a client, which belong to the originals of HNMO. Unconfirmed: upper and lower case of a login name are the same.</remarks>
public sealed class OfflinePlayerManager
{
    /// <summary>The key by which the hub allows it.</summary>
    internal const string LevelingFeature = "ultimate-autoplay:offlevel";

    private readonly ConcurrentDictionary<string, Session> _sessions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets the offline players of this moment.</summary>
    public IReadOnlyCollection<OfflinePlayer> OfflinePlayers => [.. this._sessions.Values.Select(x => x.Player).OfType<OfflinePlayer>()];

    /// <summary>Lets a character go on without its player, who is disconnected.</summary>
    /// <param name="realPlayer">The player.</param>
    /// <param name="loginName">The login name of the account.</param>
    /// <returns><c>false</c> if it isn't possible.</returns>
    public ValueTask<bool> StartAsync(Player realPlayer, string loginName) => this.StartAsync(realPlayer, loginName, null);

    /// <summary>Lets a character go on without its player, who is disconnected.</summary>
    /// <param name="realPlayer">The player.</param>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="featureGate">Knows what the hub allows; by default the one of the game.</param>
    /// <returns><c>false</c> if it isn't possible. The player stays connected, unless something has failed after the check.</returns>
    /// <remarks>Don't wait for it within the handling of a packet of the player, because the player can only leave afterwards.</remarks>
    public async ValueTask<bool> StartAsync(Player realPlayer, string loginName, IHubFeatureGate? featureGate)
    {
        var session = new Session(loginName, realPlayer.GameContext);
        if (!CanTakeOver(realPlayer, loginName) || this.GetRefusal(realPlayer, loginName, featureGate) is not null || !this._sessions.TryAdd(loginName, session))
        {
            return false;
        }

        var isStarted = false;
        try
        {
            isStarted = await TakeOverAsync(session, realPlayer, this.CleanUpAsync).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The account has to be free again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            realPlayer.Logger.LogError(ex, "An offline player couldn't be started.");
        }

        if (!isStarted)
        {
            if (session.Player is { } player)
            {
                await player.StopAsync().ConfigureAwait(false);
            }

            await this.CleanUpAsync(session).ConfigureAwait(false);
        }

        session.Begin.SetResult();
        return isStarted;
    }

    /// <summary>Starts a passive <c>/offtrade</c> personal store session by taking over from <paramref name="realPlayer"/>.</summary>
    /// <param name="realPlayer">The connected player.</param>
    /// <param name="loginName">The account login name.</param>
    /// <param name="decision">The validated <c>/offtrade</c> decision.</param>
    /// <returns><c>true</c> if the offline store started successfully.</returns>
    public async ValueTask<bool> StartOffTradeAsync(
        Player realPlayer,
        string loginName,
        HNMO.GameLogic.PlugIns.OfflineTrade.OfflineTradeDecision decision)
    {
        var session = new Session(loginName, realPlayer.GameContext);
        if (!CanTakeOver(realPlayer, loginName) || string.IsNullOrWhiteSpace(loginName) || !this._sessions.TryAdd(loginName, session))
        {
            return false;
        }

        var isStarted = false;
        try
        {
            isStarted = await TakeOverOffTradeAsync(session, realPlayer, decision, this.CleanUpAsync).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // The account has to be free again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            realPlayer.Logger.LogError(ex, "An offline trade session couldn't be started.");
        }

        if (!isStarted)
        {
            if (session.Player is { } player)
            {
                await player.StopAsync().ConfigureAwait(false);
            }

            await this.CleanUpAsync(session).ConfigureAwait(false);
        }

        session.Begin.SetResult();
        return isStarted;
    }

    /// <summary>Ends the offline players which the hub doesn't allow any more. Bots and offline stores go on.</summary>
    /// <param name="featureGate">Knows what the hub allows; by default the one of the game.</param>
    /// <returns>How many were ended.</returns>
    public async ValueTask<int> StopDisallowedOffLevelSessionsAsync(IHubFeatureGate? featureGate = null)
    {
        var sessions = this._sessions.Values
            .Where(x => x.Player is { IsOffTrade: false, Account: not { IsBot: true } } && (featureGate ?? x.Game.HubFeatureGate)?.IsAllowed(LevelingFeature) is false)
            .ToList();
        await Task.WhenAll(sessions.Select(StopAsync)).ConfigureAwait(false);
        return sessions.Count;
    }

    /// <summary>Ends the offline player of an account, and waits until it's saved and the account is free.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns>The task.</returns>
    public async ValueTask StopAsync(string loginName)
    {
        if (this._sessions.TryGetValue(loginName, out var session))
        {
            await StopAsync(session).ConfigureAwait(false);
        }
    }

    /// <summary>Ends the offline player of an account, because its player logs in on another server.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>false</c> if there was none.</returns>
    public async ValueTask<bool> StopForLoginOnOtherServerAsync(string loginName)
    {
        if (!this._sessions.TryGetValue(loginName, out var session))
        {
            return false;
        }

        await StopAsync(session).ConfigureAwait(false);
        return true;
    }

    /// <summary>Determines whether the character of an account goes on without its player, or is just beginning or ending with it.</summary>
    /// <param name="loginName">The login name.</param>
    /// <returns><c>true</c> if so.</returns>
    public bool IsActive(string loginName) => this._sessions.ContainsKey(loginName);

    /// <summary>Finds the offline player of an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="player">The offline player.</param>
    /// <returns><c>false</c> if there is none.</returns>
    public bool TryGetPlayer(string loginName, [NotNullWhen(true)] out OfflinePlayer? player)
    {
        player = this._sessions.GetValueOrDefault(loginName)?.Player;
        return player is not null;
    }

    /// <summary>Checks whether a character can go on without its player, in the same order as before.</summary>
    /// <param name="player">The player.</param>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="featureGate">Knows what the hub allows; by default the one of the game.</param>
    /// <returns>Makes the text why not; <c>null</c> if it can.</returns>
    /// <remarks>The helper of the client has to run. It has checked the place and the level of the character already.</remarks>
    internal Func<string>? GetRefusal(Player player, string loginName, IHubFeatureGate? featureGate = null)
    {
        if ((featureGate ?? player.GameContext.HubFeatureGate)?.IsAllowed(LevelingFeature) is false)
        {
            return () => PlayerMessage.OfflineLevelingDisabled;
        }

        if (player.SelectedCharacter is null)
        {
            return () => PlayerMessage.OfflineLevelingNoCharacterSelected;
        }

        if (!player.IsAlive)
        {
            return () => PlayerMessage.OfflineLevelingMustBeAlive;
        }

        if (player.CurrentMap is null)
        {
            return () => PlayerMessage.OfflineLevelingNotOnMap;
        }

        if (player.CurrentMiniGame is not null)
        {
            return () => PlayerMessage.OfflineLevelingInMiniGame;
        }

        if (player.Attributes?[Stats.IsMuHelperActive] <= 0)
        {
            return () => PlayerMessage.OfflineLevelingMuHelperNotRunning;
        }

        return this.IsActive(loginName) ? () => PlayerMessage.OfflineLevelingAlreadyActive : null;
    }

    /// <summary>Checks whether the character is stored and belongs to the account.</summary>
    private static bool CanTakeOver(Player player, string loginName)
        => player is { IsTemplatePlayer: false, SavesDisabled: false } && string.Equals(player.Account?.LoginName, loginName, StringComparison.OrdinalIgnoreCase);

    /// <summary>Lets the player leave and the offline one come, with its place, its party and its settings.</summary>
    private static async ValueTask<bool> TakeOverAsync(Session session, Player realPlayer, Func<Session, ValueTask> cleanUp)
    {
        var game = session.Game;
        var (character, settings) = (realPlayer.SelectedCharacter?.Name, realPlayer.MuHelperSettings);
        realPlayer.IsHandingOffToOffline = true;
        await realPlayer.DisconnectAsync().ConfigureAwait(false);
        await realPlayer.WaitForLogOffAsync().ConfigureAwait(false);
        if (character is null || (game is IGameServerContext server && !await server.LoginServer.TryLoginAsync(session.LoginName, server.Id).ConfigureAwait(false)))
        {
            return false;
        }

        session.HasAccount = true;
        var player = new OfflinePlayer(game) { MuHelperSettings = settings };
        player.PlayerDisconnected += _ => cleanUp(session);
        session.Player = player;
        game.LicensedPlaces.TransferToOffline(realPlayer, player);
        return (game as GameContext)?.TryAddPlayer(player) is not false && await player.InitializeAsync(session.LoginName, character).ConfigureAwait(false);
    }

    private static async ValueTask<bool> TakeOverOffTradeAsync(
        Session session,
        Player realPlayer,
        HNMO.GameLogic.PlugIns.OfflineTrade.OfflineTradeDecision decision,
        Func<Session, ValueTask> cleanUp)
    {
        var game = session.Game;
        var characterName = realPlayer.SelectedCharacter?.Name;
        var storeName = realPlayer.SelectedCharacter?.StoreName;
        var itemPrices = new Dictionary<byte, HNMO.GameLogic.PlayerShopCurrencies.ShopPrice>();
        if (realPlayer.ShopStorage is { } shop)
        {
            foreach (var item in shop.Items)
            {
                if (HNMO.GameLogic.PlayerShopCurrencies.ShopPrice.Of(item) is { } price)
                {
                    itemPrices[item.ItemSlot] = price;
                }
            }
        }

        realPlayer.IsHandingOffToOffline = true;
        await realPlayer.DisconnectAsync().ConfigureAwait(false);
        await realPlayer.WaitForLogOffAsync().ConfigureAwait(false);
        if (characterName is null || (game is IGameServerContext server && !await server.LoginServer.TryLoginAsync(session.LoginName, server.Id).ConfigureAwait(false)))
        {
            return false;
        }

        session.HasAccount = true;
        var player = new OfflinePlayer(game) { MuHelperSettings = realPlayer.MuHelperSettings };
        player.PlayerDisconnected += _ => cleanUp(session);
        session.Player = player;
        game.LicensedPlaces.TransferToOffline(realPlayer, player);
        return (game as GameContext)?.TryAddPlayer(player) is not false
            && await player.InitializeOffTradeAsync(session.LoginName, characterName, storeName, itemPrices, decision).ConfigureAwait(false);
    }

    private static async Task StopAsync(Session session)
    {
#pragma warning disable VSTHRD003 // Both end without the caller.
        await session.Begin.Task.ConfigureAwait(false);
        if (session.Player is { } player)
        {
            await player.StopAsync().ConfigureAwait(false);
        }

        await session.End.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
    }

    /// <summary>Frees the place and the account, once.</summary>
    private async ValueTask CleanUpAsync(Session session)
    {
        if (!session.TryEnd())
        {
            return;
        }

        try
        {
            if (session.Player is { } player)
            {
                session.Game.LicensedPlaces.Release(player);
            }

            if (session.HasAccount && session.Game is IGameServerContext server)
            {
                await server.LoginServer.LogOffAsync(session.LoginName, server.Id).ConfigureAwait(false);
            }
        }
        finally
        {
            this._sessions.TryRemove(session.LoginName, out _);
            session.End.SetResult();
        }
    }

    /// <summary>One account which goes on without its player.</summary>
    private sealed class Session(string loginName, IGameContext game)
    {
        private int _isEnding;

        public string LoginName => loginName;

        public IGameContext Game => game;

        /// <summary>Gets or sets a value indicating whether the login server knows it.</summary>
        public bool HasAccount { get; set; }

        public OfflinePlayer? Player { get; set; }

        /// <summary>Gets what ends as soon as the start has succeeded or failed.</summary>
        public TaskCompletionSource Begin { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Gets what ends as soon as the account is free.</summary>
        public TaskCompletionSource End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool TryEnd() => Interlocked.Exchange(ref this._isEnding, 1) == 0;
    }
}
