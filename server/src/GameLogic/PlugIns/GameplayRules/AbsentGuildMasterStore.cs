// <copyright file="AbsentGuildMasterStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.GameplayRules;

using System.IO;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.Missions;

/// <summary>
/// Keeps when the members of guilds were last in the game, for <see cref="AbsentGuildMasterPlugIn"/>. All game servers
/// of a program share one store. Time is counted in days on which the server ran, so that a server which was off for
/// weeks doesn't make every guild master absent.
/// </summary>
public sealed class AbsentGuildMasterStore
{
    private const string SectionKey = "absentGuildMasters";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };
    private static readonly Lazy<AbsentGuildMasterStore> SharedStore = new(() => new AbsentGuildMasterStore(HnmoStateStore.StateFileName));

    private static readonly MissionClock Clock = new("Australia/Sydney", 0);

    private readonly HnmoStateStore? _stateStore;
    private bool _changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AbsentGuildMasterStore"/> class.
    /// </summary>
    /// <param name="fileName">The state file; <c>null</c> keeps the data in memory only.</param>
    public AbsentGuildMasterStore(string? fileName = null)
    {
        this._stateStore = HnmoStateStore.Open(fileName);
        this.Data = this._stateStore?.ReadSection<AbsentGuildMasterData>(SectionKey, JsonOptions) ?? new AbsentGuildMasterData();
    }

    /// <summary>Gets the store which all game servers of this program share.</summary>
    public static AbsentGuildMasterStore Shared => SharedStore.Value;

    /// <summary>Gets the lock which every access holds.</summary>
    public object Lock { get; } = new();

    /// <summary>Gets the data.</summary>
    public AbsentGuildMasterData Data { get; private set; }

    /// <summary>Counts the day in the server's time zone, when it's another one than at the last call.</summary>
    /// <param name="utcNow">The current time.</param>
    /// <param name="timeZone">The server's time zone; Sydney time by default.</param>
    /// <returns>The number of days on which the server ran.</returns>
    public int CountDay(DateTime utcNow, TimeZoneInfo? timeZone = null)
    {
        var today = timeZone is null
            ? Clock.Day(utcNow).DayNumber
            : DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(utcNow.Kind == DateTimeKind.Utc ? utcNow : utcNow.ToUniversalTime(), timeZone)).DayNumber;
        if (this.Data.LastDay != today)
        {
            this.Data.LastDay = today;
            this.Data.RunDays++;
            this._changed = true;
        }

        return this.Data.RunDays;
    }

    /// <summary>Notes that a member was in the game today.</summary>
    /// <param name="guildId">The persistent identifier of the guild.</param>
    /// <param name="name">The character's name.</param>
    /// <param name="level">The character's level; <c>null</c> when it isn't known here.</param>
    public void Seen(Guid guildId, string name, int? level)
    {
        if (!this.Data.Guilds.TryGetValue(guildId, out var members))
        {
            this.Data.Guilds[guildId] = members = [];
        }

        var before = members.GetValueOrDefault(name);
        var now = new AbsentGuildMasterData.Member(this.Data.RunDays, level ?? before?.Level ?? 0);
        if (before != now)
        {
            members[name] = now;
            this._changed = true;
        }
    }

    /// <summary>Gets what is known about the members of a guild, without the ones who left it.</summary>
    /// <param name="guildId">The persistent identifier of the guild.</param>
    /// <param name="names">The names of the members.</param>
    /// <returns>The known members by name.</returns>
    public IReadOnlyDictionary<string, AbsentGuildMasterData.Member> GetMembers(Guid guildId, IReadOnlySet<string> names)
    {
        if (!this.Data.Guilds.TryGetValue(guildId, out var members))
        {
            return new Dictionary<string, AbsentGuildMasterData.Member>();
        }

        foreach (var name in members.Keys.Where(n => !names.Contains(n)).ToList())
        {
            members.Remove(name);
            this._changed = true;
        }

        return members;
    }

    /// <summary>Keeps a message for each member of a guild until the member is in the game.</summary>
    /// <param name="names">The names of the members.</param>
    /// <param name="notice">The message.</param>
    public void Tell(IEnumerable<string> names, AbsentGuildMasterData.Notice notice)
    {
        foreach (var name in names)
        {
            this.Data.Notices[name] = notice;
            this._changed = true;
        }
    }

    /// <summary>Gets the message for a player, if there is one.</summary>
    /// <param name="name">The character's name.</param>
    /// <returns>The message.</returns>
    public AbsentGuildMasterData.Notice? GetNotice(string name) => this.Data.Notices.GetValueOrDefault(name);

    /// <summary>Removes the message for a player who has got it.</summary>
    /// <param name="name">The character's name.</param>
    public void RemoveNotice(string name) => this._changed |= this.Data.Notices.Remove(name);

    /// <summary>Forgets when the members were in the game. Messages which nobody read yet stay.</summary>
    public void Forget()
    {
        if (this.Data.Guilds.Count > 0 || this.Data.RunDays > 0)
        {
            this.Data = new AbsentGuildMasterData { Notices = this.Data.Notices };
            this._changed = true;
        }
    }

    /// <summary>Saves the data when it changed. The caller holds <see cref="Lock"/>.</summary>
    public void SaveIfChanged()
    {
        if (!this._changed)
        {
            return;
        }

        try
        {
            this._stateStore?.WriteSection(SectionKey, this.Data, JsonOptions);
            this._changed = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException)
        {
            // It's saved at the next check.
        }
    }
}
