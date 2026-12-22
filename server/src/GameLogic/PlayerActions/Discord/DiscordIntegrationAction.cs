// <copyright file="DiscordIntegrationAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Discord;

using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.GameLogic.AccountLinking;
using HNMO.GameLogic.Discord;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameEvents;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The actions of the Discord integration of the game client: the integration info, and linking and unlinking
/// the account.
/// </summary>
public class DiscordIntegrationAction
{
    /// <summary>
    /// The shared cooldown tracker used by both the packet handler and the <c>/discord link</c> chat command,
    /// keyed by account ID with bounded pruning so reconnects preserve cooldown without leaking memory.
    /// </summary>
    private static readonly AccountCooldownStore SharedLastLinkCodes = new();

    /// <summary>
    /// Weak fallback cooldown tracker used only when a player has no persisted account ID.
    /// </summary>
    private static readonly ConditionalWeakTable<Player, CooldownEntry> SharedFallbackLastLinkCodes = new();

    private readonly AccountCooldownStore _lastLinkCodes;
    private readonly ConditionalWeakTable<Player, CooldownEntry> _fallbackLastLinkCodes;

    private readonly TimeProvider _timeProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordIntegrationAction"/> class.
    /// </summary>
    /// <param name="timeProvider">The time provider; the system time, if <c>null</c>.</param>
    public DiscordIntegrationAction(TimeProvider? timeProvider = null)
    {
        var share = timeProvider is null || ReferenceEquals(timeProvider, TimeProvider.System);
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._lastLinkCodes = share ? SharedLastLinkCodes : new AccountCooldownStore();
        this._fallbackLastLinkCodes = share ? SharedFallbackLastLinkCodes : new ConditionalWeakTable<Player, CooldownEntry>();
    }

    /// <summary>
    /// Gets the time a player has to wait between two link codes. Every code costs a database write and
    /// replaces the previous one, so a client which asks in a loop neither loads the database nor keeps
    /// invalidating the code the player is looking at.
    /// </summary>
    public static TimeSpan LinkCodeCooldown { get; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Removes the link of the account of the player to a Discord user.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if a link was removed.</returns>
    public static async ValueTask<bool> UnlinkAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return false;
        }

        // With the published event, the Discord bot removes the roles of the user.
        var gameServerContext = player.GameContext as IGameServerContext;
        return await CreateLinkService(player).UnlinkAccountAsync(account.GetId(), AccountLinkService.DiscordProvider, gameServerContext?.EventPublisher, gameServerContext?.Id ?? 0).ConfigureAwait(false) is not null;
    }

    /// <summary>
    /// Shows the player how the game server is connected to Discord.
    /// </summary>
    /// <param name="player">The player.</param>
    public async ValueTask ShowIntegrationInfoAsync(Player player)
    {
        var info = await this.GetIntegrationInfoAsync(player).ConfigureAwait(false);
        await player.InvokeViewPlugInAsync<IDiscordIntegrationViewPlugIn>(p => p.ShowDiscordIntegrationInfoAsync(info)).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates a one-time code to link the account of the player to a Discord user, and shows it.
    /// </summary>
    /// <param name="player">The player.</param>
    public async ValueTask RequestLinkCodeAsync(Player player)
    {
        string? code = null;
        var result = DiscordLinkCodeResult.NotAvailable;
        if (DiscordIntegrationFeaturePlugIn.GetConfiguration(player.GameContext) is not null
            && player.Account is { } account)
        {
            if (this.TryStartLinkCode(player, out _, out var reservation))
            {
                try
                {
                    code = await CreateLinkService(player).CreateCodeAsync(account.GetId(), AccountLinkService.DiscordProvider, player.SelectedCharacter?.Name).ConfigureAwait(false);
                    result = DiscordLinkCodeResult.Created;
                }
                catch
                {
                    this.ReleaseLinkCodeCooldown(player, reservation);
                    throw;
                }
            }
            else
            {
                result = DiscordLinkCodeResult.TooSoon;
            }
        }

        await player.InvokeViewPlugInAsync<IDiscordIntegrationViewPlugIn>(p => p.ShowDiscordLinkCodeAsync(result, code, AccountLinkService.CodeValidity)).ConfigureAwait(false);
    }

    /// <summary>
    /// Removes the link of the account of the player to a Discord user, and shows the updated integration info.
    /// </summary>
    /// <param name="player">The player.</param>
    public async ValueTask UnlinkAndShowInfoAsync(Player player)
    {
        await UnlinkAsync(player).ConfigureAwait(false);
        await this.ShowIntegrationInfoAsync(player).ConfigureAwait(false);
    }

    /// <summary>
    /// Gets how the game server is connected to Discord, from the point of view of the player.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns>The integration info.</returns>
    public async ValueTask<DiscordIntegrationInfo> GetIntegrationInfoAsync(Player player)
    {
        if (DiscordIntegrationFeaturePlugIn.GetConfiguration(player.GameContext) is not { } configuration)
        {
            return DiscordIntegrationInfo.None;
        }

        var linkedUserName = await GetLinkedUserNameAsync(player).ConfigureAwait(false);
        var (isGuildChatBridged, isAllianceChatBridged) = await GetGuildChatBindingsAsync(player).ConfigureAwait(false);
        return new DiscordIntegrationInfo(linkedUserName, isGuildChatBridged, isAllianceChatBridged, IsWorldChatPublished(player), configuration);
    }

    private static AccountLinkService CreateLinkService(Player player)
    {
        return new AccountLinkService(() => player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration));
    }

    private static async ValueTask<string?> GetLinkedUserNameAsync(Player player)
    {
        if (player.Account is not { } account)
        {
            return null;
        }

        var link = await CreateLinkService(player).GetLinkAsync(account.GetId(), AccountLinkService.DiscordProvider).ConfigureAwait(false);
        return link?.ExternalUserId is null ? null : link.ExternalUserName ?? string.Empty;
    }

    private static async ValueTask<(bool Guild, bool Alliance)> GetGuildChatBindingsAsync(Player player)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return (false, false);
        }

        try
        {
            using var guildContext = player.GameContext.PersistenceContextProvider.CreateNewGuildContext();
            if (await guildContext.GetGuildMembershipAsync(character.Name).ConfigureAwait(false) is not { } membership)
            {
                return (false, false);
            }

            using var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
            var allianceId = membership.AllianceMasterGuildId ?? membership.GuildId;
            var bindings = await context.GetGuildChatBindingsAsync(membership.GuildId, allianceId).ConfigureAwait(false);
            return (bindings.Any(b => b.Scope == GuildChatScope.Guild), bindings.Any(b => b.Scope == GuildChatScope.Alliance));
        }
        catch (Exception ex)
        {
            player.Logger.LogWarning(ex, "The bindings of the guild chat couldn't be checked.");
            return (false, false);
        }
    }

    /// <summary>
    /// The world chat leaves the game only when the game events publisher publishes the chat;
    /// the bot then mirrors it to the world chat channel of its layout.
    /// </summary>
    private static bool IsWorldChatPublished(Player player)
    {
        return player.GameContext.PlugInManager.GetActivePlugInsOf<IChatMessageSentPlugIn>()
            .OfType<GameEventPublisherPlugIn>()
            .Any(p => p.Configuration?.PublishChatMessages is true);
    }

    /// <summary>
    /// Takes the cooldown of the player, if it has passed.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <returns><c>true</c>, if a new link code may be created; <c>false</c>, if the player is still on cooldown.</returns>
    public bool TryStartLinkCode(Player player)
        => this.TryStartLinkCode(player, out _, out _);

    /// <summary>
    /// Takes the cooldown of the player using a monotonic clock, returning remaining wait time when active.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="remaining">Remaining cooldown when this method returns <c>false</c>.</param>
    /// <param name="reservation">Opaque reservation allowing rollback if code creation fails.</param>
    /// <returns><c>true</c>, if a new link code may be created; <c>false</c>, if the player is still on cooldown.</returns>
    internal bool TryStartLinkCode(Player player, out TimeSpan remaining, out CooldownReservation reservation)
    {
        ArgumentNullException.ThrowIfNull(player);
        var accountId = player.Account?.GetId() ?? Guid.Empty;
        if (accountId != Guid.Empty)
        {
            return this._lastLinkCodes.TryStart(accountId, this._timeProvider, out remaining, out reservation);
        }

        var now = this._timeProvider.GetTimestamp();
        var entry = this._fallbackLastLinkCodes.GetValue(player, _ => new CooldownEntry());
        lock (entry)
        {
            if (entry.HasTimestamp)
            {
                var elapsed = this._timeProvider.GetElapsedTime(entry.LastTimestamp, now);
                if (elapsed < LinkCodeCooldown)
                {
                    remaining = LinkCodeCooldown - elapsed;
                    reservation = default;
                    return false;
                }
            }

            reservation = new CooldownReservation(Guid.Empty, now, entry.HasTimestamp, entry.LastTimestamp);
            entry.HasTimestamp = true;
            entry.LastTimestamp = now;
            remaining = TimeSpan.Zero;
            return true;
        }
    }

    /// <summary>
    /// Releases a cooldown reservation if creating the link code failed before completion.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="reservation">The reservation returned by <see cref="TryStartLinkCode(Player, out TimeSpan, out CooldownReservation)"/>.</param>
    internal void ReleaseLinkCodeCooldown(Player player, CooldownReservation reservation)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (reservation.AccountId != Guid.Empty)
        {
            this._lastLinkCodes.Release(reservation);
            return;
        }

        if (this._fallbackLastLinkCodes.TryGetValue(player, out var entry))
        {
            lock (entry)
            {
                if (entry.HasTimestamp && entry.LastTimestamp == reservation.Timestamp)
                {
                    entry.HasTimestamp = reservation.HadPreviousTimestamp;
                    entry.LastTimestamp = reservation.PreviousTimestamp;
                }
            }
        }
    }

    /// <summary>
    /// Snapshot captured when reserving a link-code cooldown slot.
    /// </summary>
    internal readonly record struct CooldownReservation(Guid AccountId, long Timestamp, bool HadPreviousTimestamp, long PreviousTimestamp);

    private sealed class CooldownEntry
    {
        public bool HasTimestamp { get; set; }

        public long LastTimestamp { get; set; }
    }

    private sealed class AccountCooldownStore
    {
        private const int PruneThreshold = 256;
        private const int MaxEntries = 8192;

        private readonly Lock _lock = new();
        private readonly Dictionary<Guid, CooldownEntry> _entries = new();
        private bool _hasPruned;
        private long _lastPruneTimestamp;

        public bool TryStart(Guid accountId, TimeProvider timeProvider, out TimeSpan remaining, out CooldownReservation reservation)
        {
            var now = timeProvider.GetTimestamp();
            lock (this._lock)
            {
                this.PruneIfNeeded(timeProvider, now);
                if (this._entries.TryGetValue(accountId, out var entry))
                {
                    if (entry.HasTimestamp)
                    {
                        var elapsed = timeProvider.GetElapsedTime(entry.LastTimestamp, now);
                        if (elapsed < LinkCodeCooldown)
                        {
                            remaining = LinkCodeCooldown - elapsed;
                            reservation = default;
                            return false;
                        }
                    }

                    reservation = new CooldownReservation(accountId, now, entry.HasTimestamp, entry.LastTimestamp);
                    entry.HasTimestamp = true;
                    entry.LastTimestamp = now;
                    remaining = TimeSpan.Zero;
                    return true;
                }

                if (this._entries.Count >= MaxEntries)
                {
                    this.EvictOldest(timeProvider, now);
                }

                this._entries[accountId] = new CooldownEntry { HasTimestamp = true, LastTimestamp = now };
                reservation = new CooldownReservation(accountId, now, false, 0);
                remaining = TimeSpan.Zero;
                return true;
            }
        }

        public void Release(CooldownReservation reservation)
        {
            lock (this._lock)
            {
                if (!this._entries.TryGetValue(reservation.AccountId, out var entry)
                    || !entry.HasTimestamp
                    || entry.LastTimestamp != reservation.Timestamp)
                {
                    return;
                }

                if (reservation.HadPreviousTimestamp)
                {
                    entry.HasTimestamp = true;
                    entry.LastTimestamp = reservation.PreviousTimestamp;
                }
                else
                {
                    this._entries.Remove(reservation.AccountId);
                }
            }
        }

        private void PruneIfNeeded(TimeProvider timeProvider, long now)
        {
            if (this._entries.Count < PruneThreshold)
            {
                return;
            }

            if (this._hasPruned && timeProvider.GetElapsedTime(this._lastPruneTimestamp, now) < LinkCodeCooldown && this._entries.Count < MaxEntries)
            {
                return;
            }

            List<Guid>? expired = null;
            foreach (var (accountId, entry) in this._entries)
            {
                if (!entry.HasTimestamp || timeProvider.GetElapsedTime(entry.LastTimestamp, now) >= LinkCodeCooldown)
                {
                    (expired ??= []).Add(accountId);
                }
            }

            if (expired is not null)
            {
                foreach (var accountId in expired)
                {
                    this._entries.Remove(accountId);
                }
            }

            this._hasPruned = true;
            this._lastPruneTimestamp = now;
        }

        private void EvictOldest(TimeProvider timeProvider, long now)
        {
            var oldestKey = Guid.Empty;
            var maxElapsed = TimeSpan.MinValue;
            var found = false;
            foreach (var (accountId, entry) in this._entries)
            {
                var elapsed = entry.HasTimestamp ? timeProvider.GetElapsedTime(entry.LastTimestamp, now) : TimeSpan.MaxValue;
                if (!found || elapsed > maxElapsed)
                {
                    found = true;
                    oldestKey = accountId;
                    maxElapsed = elapsed;
                }
            }

            if (found)
            {
                this._entries.Remove(oldestKey);
            }
        }
    }
}
