// <copyright file="LiveViewPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveView;

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.EventAlerts;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;

/// <summary>
/// Watches the characters for the live view on the website: it counts what they earn, keeps the history of the days
/// and reports what a player who isn't at the game wants to know.
/// </summary>
[PlugIn]
[Display(Name = "Live character view", Description = "Counts what each character earns, keeps the history of the last days and sends the live view's alerts. The settings are on the page 'Live character view'.")]
[Guid("3B7C1C0E-8E0B-4F0D-9C53-6A5B1D2F7E94")]
public sealed class LiveViewPlugIn :
    IPeriodicTaskPlugIn,
    IPlayerGainedExperiencePlugIn,
    IAttackableGotKilledPlugIn,
    ICharacterLevelUpPlugIn
{
    /// <summary>Fewer free cells than this count as a full bag.</summary>
    internal const int FullBagCells = 4;

    /// <summary>Fewer healing potions than this are reported.</summary>
    internal const int FewPotions = 10;

    private const string FeatureId = "ultimate-autoplay:live-view";
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(5);

    /// <summary>How often the new values are added to the history which the website shows.</summary>
    private static readonly TimeSpan HistoryInterval = TimeSpan.FromMinutes(1);

    /// <summary>How often the changed history is written; it's also written when a character left and when the server stops.</summary>
    private static readonly TimeSpan SaveInterval = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan VipCheckInterval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan VipNoticeTime = TimeSpan.FromHours(24);

    /// <summary>A player who is back within this time (a reconnect, or the change to the offline mode) didn't leave.</summary>
    private static readonly TimeSpan ReturnTime = TimeSpan.FromSeconds(30);

    private readonly ConditionalWeakTable<IGameContext, WatchState> _states = [];

    /// <summary>Gets or sets the source of the settings; tests replace it.</summary>
    internal Func<LiveViewConfig> Settings { get; set; } = static () => LiveViewConfigStore.ForRealm(HnmoSeasonInstance.Current).Get();

    /// <summary>Gets or sets the store of the history; tests replace it.</summary>
    internal Func<LiveDailyHistoryStore> History { get; set; } = static () => LiveDailyHistoryStore.ForRealm(HnmoSeasonInstance.Current);

    /// <summary>Gets or sets the store of the subscriptions; tests replace it.</summary>
    internal Func<LiveAlertSubscriptionStore> Subscriptions { get; set; } = static () => LiveAlertSubscriptionStore.ForRealm(HnmoSeasonInstance.Current);

    /// <summary>Gets or sets the check of the licensed add-on; tests replace it.</summary>
    internal Func<bool> IsLicensed { get; set; } = static () => HubFeatureGate.Default.IsFeatureAllowed(FeatureId);

    /// <summary>Gets or sets what sends an alert to a browser; tests replace it.</summary>
    internal Action<IGameContext, LiveAlertSubscriptionStore, LiveAlertSubscription, LiveAlertEntry> Push { get; set; } = static (context, store, subscription, alert)
        => LiveAlertPushQueue.Shared.Add(store, subscription, alert, EventAlertsPlugIn.GetSettings(context), context.LoggerFactory.CreateLogger<LiveViewPlugIn>());

    /// <summary>Gets or sets what runs the work with files and the database, for which the game must not wait; tests replace it.</summary>
    internal Action<Action> RunInBackground { get; set; } = static work => _ = Task.Run(work);

    /// <summary>
    /// Gets the active plug-in of a game context.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The plug-in, or <see langword="null"/>.</returns>
    public static LiveViewPlugIn? Get(IGameContext? gameContext)
        => gameContext?.PlugInManager?.GetActivePlugInsOf<IPeriodicTaskPlugIn>().OfType<LiveViewPlugIn>().FirstOrDefault();

    /// <inheritdoc />
    public void ForceStart()
    {
        // It has no schedule which could be started early.
    }

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext) => this.TickAsync(gameContext, DateTimeOffset.UtcNow);

    /// <inheritdoc />
    public ValueTask PlayerGainedExperienceAsync(Player player, int experience, IAttackable killedObject, bool isMasterExperience)
    {
        if (IsWatched(player, out _, out _))
        {
            player.LiveSessionTracker.RecordExp(experience);
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        var killingPlayer = killer as Player ?? (killer as Monster)?.SummonedBy;
        if (killed is Player victim)
        {
            if (IsWatched(victim, out _, out _))
            {
                victim.LiveSessionTracker.RecordDeath();
                if (killingPlayer is not null && killingPlayer != victim)
                {
                    this.Report(victim, LiveAlertEventType.PkKilled, TimeSpan.FromMinutes(1), (killingPlayer.Name, killingPlayer.Name));
                }
                else
                {
                    var name = (killer as NonPlayerCharacter)?.Definition?.Designation;
                    this.Report(victim, LiveAlertEventType.Died, TimeSpan.FromMinutes(1), name is { } monster ? (LiveNames.English(monster), LiveNames.Vietnamese(monster)) : ("the surroundings", "môi trường"));
                }
            }
        }
        else if (killingPlayer is not null && killed is Monster && IsWatched(killingPlayer, out _, out _))
        {
            killingPlayer.LiveSessionTracker.RecordKill();
        }
        else
        {
            // Nothing to count: a gate or a trap, or nobody who is watched.
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void CharacterLeveledUp(Player player)
    {
        var level = (player.Level + (int)(player.Attributes?[Stats.MasterLevel] ?? 0)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        this.Report(player, LiveAlertEventType.LevelUp, TimeSpan.FromMinutes(10), (level, level));
    }

    /// <summary>
    /// Records an item which the player picked up from the ground. It never throws, because the caller still has to record
    /// the pickup for the host.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="item">The item.</param>
    public void ItemPickedUp(Player player, Item item)
    {
        try
        {
            if (!IsWatched(player, out _, out _))
            {
                return;
            }

            var snapshot = LiveItemSnapshotBuilder.FromItem(item, HnmoSeasonInstance.Current, slot: -1);
            player.LiveSessionTracker.RecordLoot(snapshot);
            if (LiveCharacterSessionTracker.IsRare(snapshot))
            {
                var level = snapshot.Level > 0 ? $" +{snapshot.Level}" : string.Empty;
                this.Report(player, LiveAlertEventType.RareDrop, TimeSpan.FromMinutes(1), (snapshot.NameEn + level, snapshot.NameVi + level));
            }
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "The live view could not record a picked up item.");
        }
    }

    /// <summary>
    /// Writes the history of all characters of the game context now, because its server stops.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    public void SaveHistoryNow(IGameContext gameContext)
    {
        if (!this._states.TryGetValue(gameContext, out var state))
        {
            return;
        }

        lock (state)
        {
            this.TakeAllUnsaved(state);
        }

        this.StoreHistory(state, this.IsEnabled(), gameContext.LoggerFactory.CreateLogger<LiveViewPlugIn>());
    }

    /// <summary>
    /// Looks at all characters of the game context.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns>The task.</returns>
    internal async ValueTask TickAsync(IGameContext gameContext, DateTimeOffset nowUtc)
    {
        var state = this._states.GetValue(gameContext, static _ => new WatchState());
        if (nowUtc - state.LastTickUtc < TickInterval)
        {
            return;
        }

        var players = (await gameContext.GetPlayersAsync().ConfigureAwait(false)).Concat(gameContext.OfflinePlayerManager?.OfflinePlayers ?? []).Distinct();
        lock (state)
        {
            this.LookAtAll(state, gameContext, players, nowUtc);
        }
    }

    private static bool IsWatched(Player player, out string loginName, out string characterName)
    {
        loginName = player.Account?.LoginName ?? string.Empty;
        characterName = player.SelectedCharacter?.Name ?? string.Empty;
        return loginName.Length > 0
            && characterName.Length > 0
            && player.Account is { IsBot: false, IsTemplate: false }
            && player.CurrentMap is not null
            && !player.PlayerState.CurrentState.IsDisconnectedOrFinished();
    }

    private bool IsEnabled() => this.IsLicensed() && this.Settings().Enabled;

    private void LookAtAll(WatchState state, IGameContext gameContext, IEnumerable<Player> players, DateTimeOffset nowUtc)
    {
        var elapsed = state.LastTickUtc == default ? 0 : (int)Math.Round(Math.Min(60, (nowUtc - state.LastTickUtc).TotalSeconds));
        state.LastTickUtc = nowUtc;
        var logger = gameContext.LoggerFactory.CreateLogger<LiveViewPlugIn>();
        var isEnabled = this.IsEnabled();
        foreach (var player in players)
        {
            if (!IsWatched(player, out var loginName, out var characterName))
            {
                continue;
            }

            try
            {
                this.LookAt(state, player, loginName, characterName, elapsed, isEnabled, nowUtc);
            }
            catch (Exception ex)
            {
                // The inventory can change while it's read; the next look is a few seconds away.
                logger.LogDebug(ex, "The live view could not look at a character.");
            }
        }

        var hasSomeoneLeft = false;
        foreach (var left in state.Watched.Values.Where(entry => nowUtc - entry.LastSeenUtc >= ReturnTime).ToList())
        {
            hasSomeoneLeft = true;
            state.Watched.Remove(left.LoginName);
            state.TakeUnsaved(left);
            this.ReportLeft(gameContext, left, isEnabled, nowUtc);
        }

        var isSaveDue = hasSomeoneLeft || nowUtc - state.LastSaveUtc >= SaveInterval;
        if (isSaveDue || nowUtc - state.LastHistoryUtc >= HistoryInterval)
        {
            state.LastHistoryUtc = nowUtc;
            state.LastSaveUtc = isSaveDue ? nowUtc : state.LastSaveUtc;
            this.TakeAllUnsaved(state);
            this.RunInBackground(() => this.StoreHistory(state, isEnabled, logger, isSaveDue));
        }

        if (isEnabled && nowUtc - state.LastVipCheckUtc >= VipCheckInterval)
        {
            state.LastVipCheckUtc = nowUtc;
            this.RunInBackground(() => this.CheckEndOfVip(gameContext, nowUtc, logger));
        }
    }

    private void LookAt(WatchState state, Player player, string loginName, string characterName, int elapsed, bool isEnabled, DateTimeOffset nowUtc)
    {
        var tracker = player.LiveSessionTracker;
        tracker.EnsureCharacter(characterName, nowUtc);
        if (!state.Watched.TryGetValue(loginName, out var entry) || entry.Player != player || entry.CharacterName != characterName)
        {
            if (entry is not null)
            {
                state.TakeUnsaved(entry);
            }

            entry = new WatchedCharacter(player, loginName, characterName);
            state.Watched[loginName] = entry;
            elapsed = 0;
        }

        entry.LastSeenUtc = nowUtc;
        tracker.RecordActiveTime(elapsed, nowUtc);
        if (!isEnabled)
        {
            return;
        }

        if (LiveSessionFacts.CountFreeBagCells(player) is { } freeCells)
        {
            if (freeCells < FullBagCells && !entry.IsBagReported)
            {
                entry.IsBagReported = true;
                this.Report(player, LiveAlertEventType.BagFull, TimeSpan.FromMinutes(10), default, nowUtc);
            }
            else if (freeCells >= FullBagCells * 2)
            {
                entry.IsBagReported = false;
            }
            else
            {
                // In between nothing changes, so that one item more or less isn't a new alert.
            }
        }

        if (LiveSessionFacts.IsAutoPlayActive(player))
        {
            var potions = LiveSessionFacts.CountHealingPotions(player);
            if (potions < FewPotions && !entry.ArePotionsReported)
            {
                entry.ArePotionsReported = true;
                var count = potions.ToString(System.Globalization.CultureInfo.InvariantCulture);
                this.Report(player, LiveAlertEventType.PotionsLow, TimeSpan.FromMinutes(10), (count, count), nowUtc);
            }
            else if (potions >= FewPotions * 2)
            {
                entry.ArePotionsReported = false;
            }
            else
            {
                // As with the bag: nothing changes in between.
            }
        }

        var remaining = LiveSessionFacts.GetRemainingTime(player, nowUtc).Seconds;
        if (!LiveCharacterSessionTracker.IsOfflineTimeEnding(remaining))
        {
            entry.IsEndReported = false;
        }
        else if (!entry.IsEndReported)
        {
            entry.IsEndReported = true;
            var minutes = (remaining!.Value / 60).ToString(System.Globalization.CultureInfo.InvariantCulture);
            this.Report(player, LiveAlertEventType.OfflineTimeEnding, TimeSpan.FromMinutes(10), (minutes, minutes), nowUtc);
        }
        else
        {
            // It's reported already.
        }
    }

    private void ReportLeft(IGameContext gameContext, WatchedCharacter left, bool isEnabled, DateTimeOffset nowUtc)
    {
        var tracker = left.Player.LiveSessionTracker;
        if (!isEnabled || tracker.LeftOnPurpose)
        {
            return;
        }

        if (tracker.StopReason is { } reason)
        {
            this.Send(gameContext, left.Player, left.LoginName, left.CharacterName, LiveAlertEventType.Stopped, LiveAlertTexts.Create(LiveAlertEventType.Stopped, left.CharacterName, nowUtc, LiveAlertTexts.DescribeStop(reason)));
        }
        else
        {
            this.Send(gameContext, left.Player, left.LoginName, left.CharacterName, LiveAlertEventType.Disconnected, LiveAlertTexts.Create(LiveAlertEventType.Disconnected, left.CharacterName, nowUtc));
        }
    }

    private void Report(Player player, LiveAlertEventType type, TimeSpan quietTime, (string En, string Vi) detail, DateTimeOffset? nowUtc = null)
    {
        if (!IsWatched(player, out var loginName, out var characterName) || !this.IsEnabled())
        {
            return;
        }

        var alert = LiveAlertTexts.Create(type, characterName, nowUtc ?? DateTimeOffset.UtcNow, detail);
        if (player.LiveSessionTracker.RecordAlert(alert, type, quietTime) is { } recorded)
        {
            this.Send(player.GameContext, player, loginName, characterName, type, recorded);
        }
    }

    private void Send(IGameContext gameContext, Player player, string loginName, string characterName, LiveAlertEventType type, LiveAlertEntry alert)
    {
        var store = this.Subscriptions();
        var subscriptions = store.ListForAccount(loginName, characterName)
            .Where(subscription => subscription.Events.Contains(type.ToString(), StringComparer.OrdinalIgnoreCase))
            .ToList();
        if (subscriptions.Count == 0
            || !LiveVipGateRules.IsPartAllowed(LiveSessionFacts.GetVipLevel(gameContext, player, loginName), this.Settings().RequiredVipTierFor(LiveViewParts.Push)))
        {
            return;
        }

        foreach (var subscription in subscriptions)
        {
            this.Push(gameContext, store, subscription, alert);
        }
    }

    private void TakeAllUnsaved(WatchState state)
    {
        foreach (var entry in state.Watched.Values)
        {
            state.TakeUnsaved(entry);
        }
    }

    private void StoreHistory(WatchState state, bool isEnabled, ILogger logger, bool isSaveDue = true)
    {
        // One after the other, so that the last one at the stop of the server finds everything.
        lock (state.StoreGate)
        {
            List<(string LoginName, string CharacterName, LiveDailyHistoryEntry Day)> unsaved;
            lock (state)
            {
                unsaved = [.. state.Unsaved];
                state.Unsaved.Clear();
            }

            try
            {
                if (isEnabled && unsaved.Count > 0)
                {
                    var store = this.History();
                    store.AddMany(unsaved);
                    unsaved.Clear();
                }

                if (isEnabled && isSaveDue)
                {
                    this.History().SaveChanges();
                }
            }
            catch (Exception ex)
            {
                // The store keeps what it has for the next time; what it couldn't take yet waits here.
                logger.LogWarning(ex, "The history of the live view could not be saved now.");
                lock (state)
                {
                    state.Unsaved.AddRange(unsaved);
                }
            }
        }
    }

    private void CheckEndOfVip(IGameContext gameContext, DateTimeOffset nowUtc, ILogger logger)
    {
        try
        {
            this.CheckEndOfVip(gameContext, nowUtc);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "The live view could not look for the end of the VIP.");
        }
    }

    private void CheckEndOfVip(IGameContext gameContext, DateTimeOffset nowUtc)
    {
        if (VipPlugIn.Get(gameContext)?.Configuration is not { Enabled: true })
        {
            return;
        }

        var store = this.Subscriptions();
        foreach (var subscription in store.ListForEvent(LiveAlertEventType.VipEnding))
        {
            if (VipStateStore.OpenHost().GetActiveMembership(subscription.LoginName, nowUtc.UtcDateTime) is not { } membership
                || membership.UntilUtc - nowUtc.UtcDateTime > VipNoticeTime
                || !LiveVipGateRules.IsPartAllowed(membership.LevelId, this.Settings().RequiredVipTierFor(LiveViewParts.Push))
                || !store.TryMarkEndOfVip(subscription, membership.UntilUtc))
            {
                continue;
            }

            var until = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(membership.UntilUtc, DateTimeKind.Utc), HnmoTime.ResolveZone("Australia/Sydney"))
                .ToString("HH:mm dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
            this.Push(gameContext, store, subscription, LiveAlertTexts.Create(LiveAlertEventType.VipEnding, subscription.CharacterName, nowUtc, (until, until)));
        }
    }

    private sealed class WatchedCharacter(Player player, string loginName, string characterName)
    {
        public Player Player { get; } = player;

        public string LoginName { get; } = loginName;

        public string CharacterName { get; } = characterName;

        public DateTimeOffset LastSeenUtc { get; set; }

        public bool IsBagReported { get; set; }

        public bool ArePotionsReported { get; set; }

        public bool IsEndReported { get; set; }
    }

    private sealed class WatchState
    {
        public object StoreGate { get; } = new();

        public DateTimeOffset LastTickUtc { get; set; }

        public DateTimeOffset LastHistoryUtc { get; set; }

        public DateTimeOffset LastSaveUtc { get; set; }

        public DateTimeOffset LastVipCheckUtc { get; set; }

        public Dictionary<string, WatchedCharacter> Watched { get; } = new(StringComparer.OrdinalIgnoreCase);

        public List<(string LoginName, string CharacterName, LiveDailyHistoryEntry Day)> Unsaved { get; } = [];

        public void TakeUnsaved(WatchedCharacter entry)
            => this.Unsaved.AddRange(entry.Player.LiveSessionTracker.TakeUnsavedDays().Select(day => (entry.LoginName, day.CharacterName, day.Day)));
    }
}
