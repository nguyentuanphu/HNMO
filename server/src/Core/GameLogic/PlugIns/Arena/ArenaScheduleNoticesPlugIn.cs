// <copyright file="ArenaScheduleNoticesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Properties;
using HNMO.Interfaces;

/// <summary>Broadcasts upcoming and starting Arena battle notices on home realms.</summary>
[Guid("C5A1E923-4F7B-4D86-9E2A-61B3D0F8A7C4")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ArenaScheduleNoticesPlugIn_Name), Description = nameof(PlugInResources.ArenaScheduleNoticesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ArenaScheduleNoticesPlugIn : IPeriodicTaskPlugIn
{
    private static readonly TimeSpan CacheDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan NoticeBefore = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan StartWindow = TimeSpan.FromMinutes(2);

    private static readonly object CacheLock = new();
    private static DateTime s_cachedAtUtc = DateTime.MinValue;
    private static IReadOnlyList<ArenaScheduleEntry> s_cachedSchedules = [];

    private readonly Func<IReadOnlyList<ArenaScheduleEntry>>? _scheduleProvider;
    private readonly ConditionalWeakTable<GameContext, ServerNoticeState> _states = [];
    private int _forced;

    /// <summary>Initializes a new instance of the <see cref="ArenaScheduleNoticesPlugIn"/> class.</summary>
    public ArenaScheduleNoticesPlugIn()
        : this(null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ArenaScheduleNoticesPlugIn"/> class.</summary>
    /// <param name="scheduleProvider">Optional schedule provider for testing.</param>
    public ArenaScheduleNoticesPlugIn(Func<IReadOnlyList<ArenaScheduleEntry>>? scheduleProvider)
        => this._scheduleProvider = scheduleProvider;

    /// <summary>Gets cached Arena schedule entries (30-second process cache).</summary>
    /// <param name="utcNow">Optional current UTC time.</param>
    /// <returns>The cached schedule entries.</returns>
    public static IReadOnlyList<ArenaScheduleEntry> Schedules(DateTime? utcNow = null)
    {
        var now = (utcNow ?? DateTime.UtcNow).ToUniversalTime();
        lock (CacheLock)
        {
            if (s_cachedAtUtc != DateTime.MinValue && now - s_cachedAtUtc < CacheDuration)
            {
                return s_cachedSchedules;
            }

            s_cachedAtUtc = now;
            return s_cachedSchedules;
        }
    }

    /// <inheritdoc />
    public void ForceStart() => System.Threading.Interlocked.Increment(ref this._forced);

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (gameContext.Realm == RealmKind.Arena)
        {
            return;
        }

        var state = this._states.GetValue(gameContext, _ => new());
        var now = gameContext.Clock.UtcNow;
        if (System.Threading.Interlocked.Exchange(ref this._forced, 0) == 0
            && state.LastCheckUtc != DateTime.MinValue
            && now - state.LastCheckUtc < TickInterval)
        {
            return;
        }

        state.LastCheckUtc = now;
        var entries = this._scheduleProvider?.Invoke() ?? Schedules(now);
        if (entries.Count == 0)
        {
            return;
        }

        var players = await gameContext.GetPlayersAsync().ConfigureAwait(false);
        var serverId = (gameContext as IGameServerContext)?.Id ?? (byte)0;

        foreach (var entry in entries)
        {
            var start = DateTime.SpecifyKind(entry.StartUtc.ToUniversalTime(), DateTimeKind.Utc);
            var untilStart = start - now;

            if (untilStart > TimeSpan.Zero && untilStart <= NoticeBefore)
            {
                var key = (serverId, entry.Kind, start, Starting: false);
                if (state.SentNotices.Add(key))
                {
                    var labelEn = entry.Kind.Equals("guildwar", StringComparison.OrdinalIgnoreCase) ? "Arena Guild War" : "Arena Royale";
                    var labelVi = entry.Kind.Equals("guildwar", StringComparison.OrdinalIgnoreCase) ? "Đại Chiến Bang Hội Arena" : "Sinh Tử Arena";
                    var mins = Math.Max(1, (int)Math.Ceiling(untilStart.TotalMinutes));
                    var en = $"[Arena] {labelEn} begins in {mins} minute(s)!";
                    var vi = $"[Arena] {labelVi} sẽ bắt đầu sau {mins} phút!";
                    foreach (var p in players)
                    {
                        p.ShowMessage(() => p.GetText(en, vi), MessageType.BlueNormal);
                    }
                }
            }
            else if (now >= start && now < start + StartWindow)
            {
                var key = (serverId, entry.Kind, start, Starting: true);
                if (state.SentNotices.Add(key))
                {
                    var labelEn = entry.Kind.Equals("guildwar", StringComparison.OrdinalIgnoreCase) ? "Arena Guild War" : "Arena Royale";
                    var labelVi = entry.Kind.Equals("guildwar", StringComparison.OrdinalIgnoreCase) ? "Đại Chiến Bang Hội Arena" : "Sinh Tử Arena";
                    var en = $"[Arena] {labelEn} is starting now!";
                    var vi = $"[Arena] {labelVi} đang bắt đầu!";
                    foreach (var p in players)
                    {
                        p.ShowMessage(() => p.GetText(en, vi), MessageType.BlueNormal);
                    }
                }
            }
        }
    }

    private sealed class ServerNoticeState
    {
        public DateTime LastCheckUtc { get; set; } = DateTime.MinValue;

        public HashSet<(byte ServerId, string Kind, DateTime StartUtc, bool Starting)> SentNotices { get; } = [];
    }
}
