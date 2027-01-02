// <copyright file="BotLifeCycle.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using Microsoft.Extensions.Logging;

/// <summary>Lets the bots of a running game come and go.</summary>
/// <remarks>
/// Unconfirmed: bots which are switched on later come with the next maintenance; the generator doesn't know whether other servers still
/// play the bots which it deletes; a server of its own without a stored definition plays all bots.
/// </remarks>
internal sealed class BotLifeCycle
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PartyInterval = TimeSpan.FromMinutes(60);

    private readonly GameContext _game;
    private readonly ILogger _logger;
    private readonly int _seenForcedStarts;
    private readonly DateTime _startUtc;
    private BotServerPartition? _partition;
    private DateTime _nextMaintenanceUtc;
    private DateTime _nextPresenceChangeUtc;
    private DateTime _nextPartiesUtc;
    private bool _hasBegun;
    private int _isBusy;

    /// <summary>Initializes a new instance of the <see cref="BotLifeCycle"/> class.</summary>
    /// <param name="game">The running game.</param>
    /// <param name="seenForcedStarts">How many starts were forced before.</param>
    public BotLifeCycle(GameContext game, int seenForcedStarts)
    {
        (this._game, this._seenForcedStarts) = (game, seenForcedStarts);
        this._logger = game.LoggerFactory.CreateLogger<BotLifeCycle>();
        this._startUtc = game.Clock.UtcNow + StartupDelay;
    }

    /// <summary>Gets what knows the bots.</summary>
    public BotManager Manager { get; } = new();

    /// <summary>Gets a value indicating whether something is being done.</summary>
    public bool IsBusy => Volatile.Read(ref this._isBusy) != 0;

    /// <summary>Gets or sets an optional host-level hard cap on active bots.</summary>
    public int? BotLimit { get; set; }

    /// <summary>Begins what has to be done now, unless something is still being done.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="forcedStarts">How many starts were forced.</param>
    /// <returns>The task, which only waits for the end of the bots if the hub doesn't allow them.</returns>
    public async ValueTask PulseAsync(BotConfiguration settings, int forcedStarts)
    {
        this.Manager.EnsurePolicyWatcher(this._game.PlugInManager);
        if (this._game.HubFeatureGate?.IsAllowed(BotManager.Feature) is false)
        {
            await this.Manager.StopAllAsync().ConfigureAwait(false);
            return;
        }

        if (Interlocked.CompareExchange(ref this._isBusy, 1, 0) != 0)
        {
            return;
        }

        var now = this._game.Clock.UtcNow;
        var isTime = this._hasBegun ? now >= this._nextMaintenanceUtc : now >= this._startUtc || forcedStarts != this._seenForcedStarts;
        if (!isTime)
        {
            Volatile.Write(ref this._isBusy, 0);
            return;
        }

        this._hasBegun = true;
        _ = Task.Run(() => this.WorkAsync(settings));
    }

    private async Task WorkAsync(BotConfiguration settings)
    {
        try
        {
            if (settings.PurgeBots)
            {
                await this.PurgeAsync(settings).ConfigureAwait(false);
            }
            else if (!settings.Enabled)
            {
                await this.Manager.StopAllAsync().ConfigureAwait(false);
                this._partition = null;
            }
            else if (this._partition is { } partition)
            {
                await this.MaintainAsync(settings, partition).ConfigureAwait(false);
            }
            else
            {
                await this.StartAsync(settings).ConfigureAwait(false);
            }
        }
#pragma warning disable CA1031 // The next time is a new chance.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            this._logger.LogError(ex, "Something failed for the bots.");
        }
        finally
        {
            this._nextMaintenanceUtc = this._game.Clock.UtcNow + MaintenanceInterval;
            Volatile.Write(ref this._isBusy, 0);
        }
    }

    private int GetCharactersPerAccount(BotConfiguration settings) => settings.GetEffectiveCharactersPerAccount(this._game.Configuration.MaximumCharactersPerAccount);

    private async ValueTask<BotServerPartition> GetPartitionAsync(BotConfiguration settings)
    {
        var id = (this._game as IGameServerContext)?.Id ?? 0;
        using var context = this._game.PersistenceContextProvider.CreateNewTypedContext(typeof(GameServerDefinition), false);
        var servers = (await context.GetAsync<GameServerDefinition>().ConfigureAwait(false))
            .Select(x => (x.ServerID, BotServerPartition.GetCapacity(x.ServerConfiguration?.MaximumPlayers ?? 0, settings.GetEffectiveBotCapacityPercent(), this.GetCharactersPerAccount(settings))))
            .ToList();
        return BotServerPartition.Split(servers, settings.NumberOfAccounts).FirstOrDefault(x => x.ServerId == id)
            ?? new(id, 1, servers.Count == 0 ? Math.Max(0, settings.NumberOfAccounts) : 0, servers.Count == 0);
    }

    /// <summary>Ends all bots; one server deletes them and switches them off for all.</summary>
    private async ValueTask PurgeAsync(BotConfiguration settings)
    {
        await this.Manager.StopAllAsync().ConfigureAwait(false);
        this._partition = null;
        if ((await this.GetPartitionAsync(settings).ConfigureAwait(false)).IsGenerator)
        {
            await new BotGenerator(this._game).DeleteAllBotsAsync().ConfigureAwait(false);
            (settings.PurgeBots, settings.ResetBots, settings.Enabled) = (false, false, false);
            await this.SaveAsync(settings).ConfigureAwait(false);
        }
    }

    private async ValueTask StartAsync(BotConfiguration settings)
    {
        var partition = await this.GetPartitionAsync(settings).ConfigureAwait(false);
        var generator = new BotGenerator(this._game);
        if (partition.IsGenerator && settings.ResetBots)
        {
            await generator.DeleteAllBotsAsync().ConfigureAwait(false);
            settings.ResetBots = false;
            await this.SaveAsync(settings).ConfigureAwait(false);
        }

        var space = this.GetSpace(settings);
        foreach (var login in settings.ParseProofOfConceptAccounts())
        {
            if (this.Manager.BotCount >= space || !this.IsSwitchedOn())
            {
                break;
            }

            await this.Manager.SpawnBotAsync(this._game, login, allowNonBotAccount: true).ConfigureAwait(false);
        }

        if (partition.IsGenerator)
        {
            // Without a limit, new bots have no resets.
            var resets = new FeaturePlugInContainer(this._game.PlugInManager).GetPlugIn<ResetFeaturePlugIn>()?.Configuration?.ResetLimit ?? 0;
            var profile = BotStartupProfile.For(settings, this._game.Configuration.MaximumLevel, resets);
            await generator.EnsureBotsAsync(settings.NumberOfAccounts, this.GetCharactersPerAccount(settings), profile).ConfigureAwait(false);
        }

        this._partition = partition;
        await this.SpawnMissingAsync(settings, partition, int.MaxValue).ConfigureAwait(false);
        await this.FormPartiesAsync().ConfigureAwait(false);
    }

    private async ValueTask MaintainAsync(BotConfiguration settings, BotServerPartition partition)
    {
        foreach (var bot in this.Manager.Bots.Where(x => x.AwaitsMasterRestart || x.AwaitsFaultRestart).ToList())
        {
            await this.Manager.RestartBotAsync(this._game, bot).ConfigureAwait(false);
        }

        await this.Manager.RespawnDisconnectedAsync(this._game).ConfigureAwait(false);
        if (!settings.PresenceRotation)
        {
            await this.SpawnMissingAsync(settings, partition, int.MaxValue).ConfigureAwait(false);
        }
        else if (this._game.Clock.UtcNow >= this._nextPresenceChangeUtc)
        {
            var target = await this.GetTargetAsync(settings, partition).ConfigureAwait(false);
            if (this.GetBots(settings, partition).Count(x => this.Manager.IsActive(x.Login, x.Slot)) > target)
            {
                var logins = this.GetBots(settings, partition).Select(x => x.Login).ToHashSet(StringComparer.OrdinalIgnoreCase);
                await this.Manager.StopRandomBotAsync(logins.Contains).ConfigureAwait(false);
                this._nextPresenceChangeUtc = this._game.Clock.UtcNow + MaintenanceInterval;
            }
            else if (this.GetBots(settings, partition).Count(x => this.Manager.IsActive(x.Login, x.Slot)) < target)
            {
                await this.SpawnMissingAsync(settings, partition, 1).ConfigureAwait(false);
                this._nextPresenceChangeUtc = this._game.Clock.UtcNow + MaintenanceInterval;
            }
        }

        if (this._game.Clock.UtcNow >= this._nextPartiesUtc)
        {
            await this.FormPartiesAsync().ConfigureAwait(false);
        }
    }

    private ValueTask FormPartiesAsync()
    {
        this._nextPartiesUtc = this._game.Clock.UtcNow + PartyInterval;
        return this.Manager.FormPartiesAsync(this._game);
    }

    /// <summary>Gets all bots which this server plays, whether they are there or not.</summary>
    private IEnumerable<(string Login, byte Slot)> GetBots(BotConfiguration settings, BotServerPartition partition)
        => Enumerable.Range(partition.FirstAccount, partition.AccountCount)
            .SelectMany(x => Enumerable.Range(0, this.GetCharactersPerAccount(settings)).Select(slot => (BotGenerator.GetLoginName(x), (byte)slot)));

    /// <summary>Determines whether the plug-in is still switched on.</summary>
    private bool IsSwitchedOn() => BotFeaturePlugIn.GetConfiguration(this._game) is not null;

    /// <summary>Gets how many bots the server can have.</summary>
    private int GetSpace(BotConfiguration settings)
    {
        var capacity = this._game is IGameServerContext { ServerConfiguration: { } server }
            ? BotServerPartition.GetCapacity(server.MaximumPlayers, settings.GetEffectiveBotCapacityPercent(), 1)
            : int.MaxValue;
        return BotServerPartition.ApplyBotLimit(capacity, this.BotLimit);
    }

    private int GetTarget(BotConfiguration settings, BotServerPartition partition, int realPlayerCount = 0)
    {
        var population = partition.AccountCount * this.GetCharactersPerAccount(settings);
        var desired = settings.PresenceRotation
            ? BotPresence.GetTarget(
                population,
                settings.MinOnlineSharePercent,
                TimeZoneInfo.ConvertTimeFromUtc(this._game.Clock.UtcNow, this._game.ServerTimeZone).Hour,
                realPlayerCount,
                this.BotLimit)
            : population;
        return BotServerPartition.ApplyBotLimit(desired, this.BotLimit);
    }

    private async ValueTask<int> GetTargetAsync(BotConfiguration settings, BotServerPartition partition)
    {
        var realPlayers = (await this._game.GetPlayersAsync().ConfigureAwait(false)).Count(p => p is not BotPlayer);
        return this.GetTarget(settings, partition, realPlayers);
    }

    /// <summary>Brings bots of this server into the game, in any order, until there are enough.</summary>
    private async ValueTask SpawnMissingAsync(BotConfiguration settings, BotServerPartition partition, int maximum)
    {
        var all = this.GetBots(settings, partition).ToList();
        var missing = all.Where(x => !this.Manager.IsActive(x.Login, x.Slot)).ToArray();
        for (var i = missing.Length - 1; i > 0; i--)
        {
            var j = Rand.NextInt(0, i + 1);
            (missing[i], missing[j]) = (missing[j], missing[i]);
        }

        maximum = Math.Min(maximum, await this.GetTargetAsync(settings, partition).ConfigureAwait(false) - (all.Count - missing.Length));
        if (this.BotLimit is { } hardLimit)
        {
            maximum = Math.Min(maximum, Math.Max(0, Math.Max(0, hardLimit) - this.Manager.BotCount));
        }

        foreach (var (login, slot) in missing)
        {
            if (maximum <= 0 || !this.IsSwitchedOn())
            {
                return;
            }

            if (await this.Manager.SpawnBotAsync(this._game, login, slot).ConfigureAwait(false))
            {
                maximum--;
            }
        }
    }

    private async ValueTask SaveAsync(BotConfiguration settings)
    {
        if (!await StoredPlugInSettings.SaveAsync(this._game, typeof(BotFeaturePlugIn), settings).ConfigureAwait(false))
        {
            this._logger.LogWarning("The settings of the bots aren't stored, so the same is done again with the next start.");
        }
    }
}
