// <copyright file="AbsentGuildMasterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.Interfaces;
using HNMO.PlugIns;

/// <summary>
/// Passes a guild to another member when its master wasn't in the game for the days which the host set
/// (<see cref="GuildLimitsConfiguration.AbsentMasterDays"/>). The old master stays in the guild as a normal member.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.AbsentGuildMasterPlugIn_Name), Description = nameof(PlugInResources.AbsentGuildMasterPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("3F6A9D18-7C42-4E0B-B5D7-92E1C8A4F630")]
public sealed class AbsentGuildMasterPlugIn : IPeriodicTaskPlugIn
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private readonly ConditionalWeakTable<GameContext, StrongBox<DateTime>> _nextCheck = new();
    private readonly AbsentGuildMasterStore? _store;

    /// <summary>
    /// Initializes a new instance of the <see cref="AbsentGuildMasterPlugIn"/> class.
    /// </summary>
    public AbsentGuildMasterPlugIn()
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="AbsentGuildMasterPlugIn"/> class.
    /// </summary>
    /// <param name="store">The store to use in place of the shared one.</param>
    internal AbsentGuildMasterPlugIn(AbsentGuildMasterStore store)
    {
        this._store = store;
    }

    private AbsentGuildMasterStore Store => this._store ?? AbsentGuildMasterStore.Shared;

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var now = DateTime.UtcNow;
        var next = this._nextCheck.GetValue(gameContext, _ => new StrongBox<DateTime>(now));
        if (now < next.Value || gameContext is not IGameServerContext serverContext)
        {
            return;
        }

        next.Value = now.Add(Interval);
        await this.CheckAsync(serverContext, now).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        // The check runs every minute by itself.
    }

    /// <summary>Notes who is in the game, and passes on the guilds whose master is away for too long.</summary>
    /// <param name="gameContext">The game server.</param>
    /// <param name="utcNow">The current time.</param>
    internal async ValueTask CheckAsync(IGameServerContext gameContext, DateTime utcNow)
    {
        var players = (await gameContext.GetPlayersAsync().ConfigureAwait(false))
            .Where(p => p.SelectedCharacter is not null && p.CurrentMap is not null)
            .ToList();
        await this.DeliverNoticesAsync(players).ConfigureAwait(false);

        var limits = gameContext.PlugInManager.GetActivePlugInsOf<IGuildCreatingPlugIn>().OfType<GuildLimitsPlugIn>().FirstOrDefault()?.Configuration;
        if (limits is not { AbsentMasterDays: > 0 })
        {
            lock (this.Store.Lock)
            {
                this.Store.Forget();
                this.Store.SaveIfChanged();
            }

            return;
        }

        int today;
        lock (this.Store.Lock)
        {
            today = this.Store.CountDay(utcNow, gameContext.ServerTimeZone);
        }

        foreach (var guild in players.Where(p => p.GuildStatus is not null && !BotFairnessRules.IsBot(p)).GroupBy(p => p.GuildStatus!.GuildId))
        {
            try
            {
                await this.CheckGuildAsync(gameContext, guild.Key, [.. guild], limits, today).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                gameContext.LoggerFactory.CreateLogger<AbsentGuildMasterPlugIn>().LogError(ex, "Couldn't check the master of guild {GuildId}.", guild.Key);
            }
        }

        lock (this.Store.Lock)
        {
            this.Store.SaveIfChanged();
        }
    }

    private async ValueTask CheckGuildAsync(IGameServerContext gameContext, uint guildId, IReadOnlyList<Player> players, GuildLimitsConfiguration limits, int today)
    {
        if (await gameContext.GuildServer.GetPersistentGuildIdAsync(guildId).ConfigureAwait(false) is not { } persistentId)
        {
            return;
        }

        var members = (await gameContext.GuildServer.GetGuildListAsync(guildId).ConfigureAwait(false)).Where(m => m.PlayerName is not null).ToList();
        if (members.FirstOrDefault(m => m.PlayerPosition == GuildPosition.GuildMaster) is not { PlayerName: { } masterName } master)
        {
            return;
        }

        string? successor;
        int absentDays;
        lock (this.Store.Lock)
        {
            foreach (var player in players)
            {
                this.Store.Seen(persistentId, player.SelectedCharacter!.Name, (int)(player.Attributes?[Stats.Level] ?? 0));
            }

            var known = this.Store.GetMembers(persistentId, members.Select(m => m.PlayerName!).ToHashSet());
            if (master.ServerId != IGuildServer.OfflineServerId || !known.TryGetValue(masterName, out var seenMaster))
            {
                // In the game, or seen for the first time: the days count from today.
                this.Store.Seen(persistentId, masterName, null);
                return;
            }

            // The day on which it was last in the game, and today, aren't full days.
            absentDays = today - seenMaster.LastDay;
            if (absentDays <= limits.AbsentMasterDays)
            {
                return;
            }

            successor = members
                .Where(m => m != master
                            && known.TryGetValue(m.PlayerName!, out var seen)
                            && today - seen.LastDay <= limits.AbsentMasterDays
                            && seen.Level > 0
                            && seen.Level >= limits.MinimumCreateLevel)
                .OrderBy(m => m.PlayerPosition switch
                {
                    GuildPosition.AssistantMaster => 0,
                    GuildPosition.BattleMaster => 1,
                    _ => 2,
                })
                .ThenByDescending(m => known[m.PlayerName!].LastDay)
                .ThenByDescending(m => known[m.PlayerName!].Level)
                .ThenBy(m => m.PlayerName, StringComparer.Ordinal)
                .FirstOrDefault()?.PlayerName;
        }

        if (successor is null
            || !await gameContext.GuildServer.PassLeadershipAsync(guildId, masterName, successor).ConfigureAwait(false))
        {
            return;
        }

        gameContext.LoggerFactory.CreateLogger<AbsentGuildMasterPlugIn>().LogInformation(
            "Guild {GuildId}: {NewMaster} is the new guild master, because {OldMaster} was away for {Days} days.", persistentId, successor, masterName, absentDays);
        lock (this.Store.Lock)
        {
            this.Store.Tell(members.Select(m => m.PlayerName!), new AbsentGuildMasterData.Notice(masterName, successor, limits.AbsentMasterDays));
        }

        await this.DeliverNoticesAsync(players).ConfigureAwait(false);
    }

    private async ValueTask DeliverNoticesAsync(IEnumerable<Player> players)
    {
        // A character which plays on without its player can't read a message.
        foreach (var player in players.Where(p => p is not Offline.OfflinePlayer))
        {
            var name = player.SelectedCharacter!.Name;
            AbsentGuildMasterData.Notice? notice;
            lock (this.Store.Lock)
            {
                notice = this.Store.GetNotice(name);
            }

            if (notice is null)
            {
                continue;
            }

            if (name == notice.OldMaster)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GuildPassedToOther), notice.Days, notice.NewMaster).ConfigureAwait(false);
            }
            else if (name == notice.NewMaster)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GuildPassedToYou), notice.OldMaster, notice.Days).ConfigureAwait(false);
            }
            else
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.GuildPassed), notice.NewMaster, notice.OldMaster, notice.Days).ConfigureAwait(false);
            }

            lock (this.Store.Lock)
            {
                this.Store.RemoveNotice(name);
                this.Store.SaveIfChanged();
            }
        }
    }
}
