// <copyright file="BotManager.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using Microsoft.Extensions.Logging;

/// <summary>Knows the bots of a running game.</summary>
/// <remarks>Missing: the parties of the bots.</remarks>
public sealed class BotManager
{
    /// <summary>The key by which the hub allows bots.</summary>
    public const string Feature = "scale-bots:ai-bots";

    private readonly ConcurrentDictionary<(string Login, byte Slot), Session> _sessions = new();
    private readonly ConcurrentDictionary<(string Login, byte Slot), Session> _disconnected = new();
    private PlugInManager? _watched;
    private int _stops;

    /// <summary>Gets the bots of this moment.</summary>
    public IReadOnlyCollection<BotPlayer> Bots => [.. this._sessions.Values.Where(x => x.IsStarted).Select(x => x.Bot)];

    /// <summary>Gets the number of bots.</summary>
    public int BotCount => this.Bots.Count;

    /// <summary>Brings a bot into the game.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="loginName">The login name of its account.</param>
    /// <param name="characterSlot">The slot of its character; by default the first one.</param>
    /// <param name="allowNonBotAccount">Whether it can be the account of a player.</param>
    /// <returns><c>false</c> if it isn't possible, for example because it's there already.</returns>
    /// <remarks>Unconfirmed: only an account which can belong to a player is taken at the login server, so that the player can't come at the same time.</remarks>
    public async ValueTask<bool> SpawnBotAsync(IGameContext gameContext, string loginName, byte? characterSlot = null, bool allowNonBotAccount = false)
    {
        if (gameContext.HubFeatureGate?.IsAllowed(Feature) is false)
        {
            return false;
        }

        var stops = Volatile.Read(ref this._stops);
        var session = new Session(new(gameContext), loginName, allowNonBotAccount);
        session.Bot.PlayerDisconnected += _ => this.OnDisconnectedAsync(session);
        try
        {
            if (allowNonBotAccount && gameContext is IGameServerContext server)
            {
                session.HasAccount = await server.LoginServer.TryLoginAsync(loginName, server.Id).ConfigureAwait(false);
            }

            session.IsStarted = session.HasAccount == (allowNonBotAccount && gameContext is IGameServerContext)
                && (gameContext as GameContext)?.TryAddPlayer(session.Bot) is not false
                && await session.Bot.InitializeAsync(loginName, account => this.Select(session, account, characterSlot)).ConfigureAwait(false)
                && stops == Volatile.Read(ref this._stops);
        }
#pragma warning disable CA1031 // The others have to come.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            session.Bot.Logger.LogError(ex, "A bot of the account {Account} couldn't be started.", loginName);
        }

        if (!session.IsStarted)
        {
            await session.StopAsync().ConfigureAwait(false);
            await this.OnDisconnectedAsync(session).ConfigureAwait(false);
        }

        return session.IsStarted;
    }

    /// <summary>Ends all bots, also those which are just coming. They don't come again by themselves.</summary>
    /// <returns>The task.</returns>
    public async ValueTask StopAllAsync()
    {
        Interlocked.Increment(ref this._stops);
        await Task.WhenAll(this._sessions.Values.Where(x => x.IsStarted).Select(x => x.StopAsync())).ConfigureAwait(false);
        this._disconnected.Clear();
    }

    /// <summary>Determines whether a character is there as a bot, or is just coming.</summary>
    /// <param name="loginName">The login name of the account.</param>
    /// <param name="slot">The slot of the character.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public bool IsActive(string loginName, byte slot) => this._sessions.ContainsKey(GetKey(loginName, slot));

    /// <summary>Makes the parties of the bots anew. Who is with a player stays there.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <returns>The task.</returns>
    public ValueTask FormPartiesAsync(IGameContext gameContext)
    {
        BotPartyHandler.FormParties([.. this.Bots.Where(x => x.GameContext == gameContext)], Rand.GetRandomizer());
        return default;
    }

    /// <summary>Ends any bot. It doesn't come again by itself.</summary>
    /// <param name="canStop">Decides by the login name which bots are possible; by default all are.</param>
    /// <returns>The login name of its account; <c>null</c> if there is no bot.</returns>
    public async ValueTask<string?> StopRandomBotAsync(Func<string, bool>? canStop = null)
    {
        var sessions = this._sessions.Values.Where(x => x.IsStarted && canStop?.Invoke(x.LoginName) is not false).ToList();
        if (sessions.Count == 0)
        {
            return null;
        }

        var session = sessions[sessions[0].Bot.Random.NextInt(0, sessions.Count)];
        await session.StopAsync().ConfigureAwait(false);
        return session.LoginName;
    }

    /// <summary>Ends a bot and brings its character into the game again.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="bot">The bot.</param>
    /// <returns><c>false</c> if it isn't there any more, or doesn't come again. Then <see cref="RespawnDisconnectedAsync"/> tries it later.</returns>
    public async ValueTask<bool> RestartBotAsync(IGameContext gameContext, BotPlayer bot)
    {
        if (this._sessions.Values.FirstOrDefault(x => x.Bot == bot) is not { Slot: { } slot } session)
        {
            return false;
        }

        await session.StopAsync().ConfigureAwait(false);
        if (await this.SpawnBotAsync(gameContext, session.LoginName, slot, session.CanBePlayer).ConfigureAwait(false))
        {
            return true;
        }

        this._disconnected[GetKey(session.LoginName, slot)] = session;
        return false;
    }

    /// <summary>Brings the bots back which have left without being asked to.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="failedRespawns">Gets those which don't come. Without it, the next call tries them again.</param>
    /// <returns>How many have come.</returns>
    public async ValueTask<int> RespawnDisconnectedAsync(IGameContext gameContext, ICollection<(string Login, byte Slot)>? failedRespawns = null)
    {
        var result = 0;
        foreach (var (key, session) in this._disconnected.ToList())
        {
            if (!this._disconnected.TryRemove(key, out _) || this._sessions.ContainsKey(key))
            {
                continue;
            }

            await session.Bot.WaitForSaveAsync().ConfigureAwait(false);
            if (await this.SpawnBotAsync(gameContext, session.LoginName, key.Slot, session.CanBePlayer).ConfigureAwait(false))
            {
                result++;
            }
            else if (failedRespawns is null)
            {
                this._disconnected[key] = session;
            }
            else
            {
                failedRespawns.Add((session.LoginName, key.Slot));
            }
        }

        return result;
    }

    /// <summary>Ends all bots as soon as their plug-in is switched off, because it isn't called any more then. Only the first call does something.</summary>
    /// <param name="plugInManager">The plug-ins.</param>
    public void EnsurePolicyWatcher(PlugInManager plugInManager)
    {
        if (Interlocked.CompareExchange(ref this._watched, plugInManager, null) is null)
        {
            plugInManager.PlugInDeactivated += (_, args) =>
            {
                if (args.PlugInType == typeof(BotFeaturePlugIn))
                {
                    _ = this.StopAllAsync().AsTask();
                }
            };
        }
    }

    private static (string Login, byte Slot) GetKey(string loginName, byte slot) => (loginName.ToUpperInvariant(), slot);

    /// <summary>Selects the character of a bot, unless it's there already.</summary>
    private Character? Select(Session session, Account account, byte? slot)
    {
        if ((!account.IsBot && !session.CanBePlayer)
            || account.Characters.OrderBy(x => x.CharacterSlot).FirstOrDefault(x => slot is null || x.CharacterSlot == slot) is not { } character
            || !this._sessions.TryAdd(GetKey(account.LoginName, character.CharacterSlot), session))
        {
            return null;
        }

        (session.LoginName, session.Slot) = (account.LoginName, character.CharacterSlot);
        return character;
    }

    /// <summary>Forgets a bot, once.</summary>
    private async ValueTask OnDisconnectedAsync(Session session)
    {
        if (!session.TryEnd())
        {
            return;
        }

        try
        {
            if (session.HasAccount && session.Bot.GameContext is IGameServerContext server)
            {
                await server.LoginServer.LogOffAsync(session.LoginName, server.Id).ConfigureAwait(false);
            }
        }
        finally
        {
            if (session.Slot is { } slot)
            {
                var key = GetKey(session.LoginName, slot);
                if (!session.IsStopping)
                {
                    this._disconnected[key] = session;
                }

                this._sessions.TryRemove(key, out _);
            }

            session.End.SetResult();
        }
    }

    /// <summary>One bot from its start to its end.</summary>
    private sealed class Session(BotPlayer bot, string loginName, bool canBePlayer)
    {
        private int _isEnding;

        public BotPlayer Bot => bot;

        public string LoginName { get; set; } = loginName;

        public byte? Slot { get; set; }

        public bool CanBePlayer => canBePlayer;

        /// <summary>Gets or sets a value indicating whether the login server knows it.</summary>
        public bool HasAccount { get; set; }

        public bool IsStarted { get; set; }

        public bool IsStopping { get; private set; }

        /// <summary>Gets what ends as soon as the bot is forgotten.</summary>
        public TaskCompletionSource End { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public bool TryEnd() => Interlocked.Exchange(ref this._isEnding, 1) == 0;

        /// <summary>Ends the bot, and waits until it's saved and forgotten.</summary>
        public async Task StopAsync()
        {
            this.IsStopping = true;
            await this.Bot.RunLoggedAsync(this.Bot.StopAsync).ConfigureAwait(false);
            if (this.IsStarted)
            {
#pragma warning disable VSTHRD003 // It ends without the caller.
                await this.End.Task.ConfigureAwait(false);
#pragma warning restore VSTHRD003
            }
        }
    }
}
