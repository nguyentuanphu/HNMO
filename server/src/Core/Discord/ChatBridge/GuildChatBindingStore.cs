// <copyright file="GuildChatBindingStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Discord;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

/// <summary>
/// Persists and caches realm-scoped <see cref="GuildChatBinding"/> rows under a single async lock.
/// </summary>
public sealed class GuildChatBindingStore
{
    private readonly Func<IPlayerContext> _createContext;
    private readonly DiscordRealmProfile _realm;
    private readonly TimeProvider _timeProvider;
    private readonly SemaphoreSlim _lock = new(1, 1);

    private Dictionary<ulong, GuildChatBinding> _byChannel = [];
    private Dictionary<(Guid GuildId, GuildChatScope Scope), GuildChatBinding> _byGuildScope = [];

    /// <summary>
    /// Initializes a new instance of the <see cref="GuildChatBindingStore"/> class.
    /// </summary>
    /// <param name="createContext">Persistence context factory.</param>
    /// <param name="realm">Realm profile controlling <c>GuildChatBinding.Provider</c>.</param>
    /// <param name="timeProvider">Optional time provider.</param>
    public GuildChatBindingStore(Func<IPlayerContext> createContext, DiscordRealmProfile realm, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(createContext);
        ArgumentNullException.ThrowIfNull(realm);
        this._createContext = createContext;
        this._realm = realm;
        this._timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <summary>Gets the realm-scoped provider key stored in <c>GuildChatBinding.Provider</c>.</summary>
    public string Provider => this._realm.GuildChatProvider;

    /// <summary>Reloads all bindings belonging to this realm's <see cref="Provider"/> into memory.</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The loaded bindings.</returns>
    public async ValueTask<IReadOnlyList<GuildChatBinding>> ReloadAsync(CancellationToken cancellationToken = default)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var context = this._createContext();
            var all = await context.GetAsync<GuildChatBinding>(cancellationToken).ConfigureAwait(false);
            var realmRows = all
                .Where(b => string.Equals(b.Provider, this.Provider, StringComparison.Ordinal))
                .ToList();

            this.RebuildCache(realmRows);
            return realmRows;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Returns cached bindings belonging to this realm.</summary>
    /// <returns>Snapshot of cached bindings.</returns>
    public IReadOnlyList<GuildChatBinding> GetAllCached()
    {
        var snapshot = Volatile.Read(ref this._byChannel);
        return [.. snapshot.Values];
    }

    /// <summary>Looks up a cached binding by Discord channel ID.</summary>
    /// <param name="channelId">Channel snowflake ID.</param>
    /// <returns>The binding, or <see langword="null"/>.</returns>
    public GuildChatBinding? FindByChannel(ulong channelId)
    {
        var snapshot = Volatile.Read(ref this._byChannel);
        return snapshot.TryGetValue(channelId, out var binding) ? binding : null;
    }

    /// <summary>Looks up a cached binding by persistent guild ID and scope.</summary>
    /// <param name="guildId">Persistent guild ID.</param>
    /// <param name="scope">Guild or alliance scope.</param>
    /// <returns>The binding, or <see langword="null"/>.</returns>
    public GuildChatBinding? FindByGuild(Guid guildId, GuildChatScope scope)
    {
        var snapshot = Volatile.Read(ref this._byGuildScope);
        return snapshot.TryGetValue((guildId, scope), out var binding) ? binding : null;
    }

    /// <summary>Attempts to add a binding atomically, checking <c>AlreadyBound</c> and <c>ChannelInUse</c>.</summary>
    /// <param name="guildId">Persistent guild ID.</param>
    /// <param name="scope">Guild or alliance scope.</param>
    /// <param name="serverId">Discord guild snowflake ID.</param>
    /// <param name="channelId">Discord channel snowflake ID.</param>
    /// <param name="isHosted">Whether hosted on the routing guild.</param>
    /// <param name="boundBy">Character name creating the binding.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Result and existing conflicting binding when applicable.</returns>
    public async ValueTask<(DiscordChatBindResult Result, GuildChatBinding? Existing)> BindAsync(
        Guid guildId,
        GuildChatScope scope,
        ulong serverId,
        ulong channelId,
        bool isHosted,
        string boundBy,
        CancellationToken cancellationToken = default)
    {
        var channelIdText = channelId.ToString(CultureInfo.InvariantCulture);
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var context = this._createContext();
            var rows = (await context.GetAsync<GuildChatBinding>(cancellationToken).ConfigureAwait(false))
                .Where(b => string.Equals(b.Provider, this.Provider, StringComparison.Ordinal))
                .ToList();

            var byChannel = rows.FirstOrDefault(b => string.Equals(b.ExternalChannelId, channelIdText, StringComparison.Ordinal));
            if (byChannel is not null)
            {
                return (DiscordChatBindResult.ChannelInUse, byChannel);
            }

            var byGuild = rows.FirstOrDefault(b => b.GuildId == guildId && b.Scope == scope);
            if (byGuild is not null)
            {
                return (DiscordChatBindResult.AlreadyBound, byGuild);
            }

            var created = context.CreateNew<GuildChatBinding>();
            created.GuildId = guildId;
            created.Scope = scope;
            created.Provider = this.Provider;
            created.ExternalServerId = serverId.ToString(CultureInfo.InvariantCulture);
            created.ExternalChannelId = channelIdText;
            created.IsHosted = isHosted;
            created.BoundBy = boundBy;
            created.BoundAt = this._timeProvider.GetUtcNow().UtcDateTime;
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            rows.Add(created);
            this.RebuildCache(rows);
            return (DiscordChatBindResult.Success, created);
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>
    /// Removes bindings matching <paramref name="guildId"/> and/or <paramref name="channelId"/>.
    /// Passing both <see langword="null"/> throws <see cref="ArgumentException"/> to prevent wiping all bindings.
    /// </summary>
    /// <param name="guildId">Optional Discord server ID filter.</param>
    /// <param name="channelId">Optional Discord channel ID filter.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Number of removed bindings.</returns>
    public async ValueTask<int> RemoveAsync(ulong? guildId, ulong? channelId, CancellationToken cancellationToken = default)
    {
        if (guildId is null && channelId is null)
        {
            throw new ArgumentException("At least one of guildId or channelId must be specified to remove chat bindings.");
        }

        var guildText = guildId?.ToString(CultureInfo.InvariantCulture);
        var channelText = channelId?.ToString(CultureInfo.InvariantCulture);

        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var context = this._createContext();
            var rows = (await context.GetAsync<GuildChatBinding>(cancellationToken).ConfigureAwait(false))
                .Where(b => string.Equals(b.Provider, this.Provider, StringComparison.Ordinal))
                .ToList();

            var toRemove = rows.Where(b =>
                (guildText is null || string.Equals(b.ExternalServerId, guildText, StringComparison.Ordinal))
                && (channelText is null || string.Equals(b.ExternalChannelId, channelText, StringComparison.Ordinal))).ToList();

            if (toRemove.Count == 0)
            {
                return 0;
            }

            foreach (var row in toRemove)
            {
                await context.DeleteAsync(row).ConfigureAwait(false);
                rows.Remove(row);
            }

            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            this.RebuildCache(rows);
            return toRemove.Count;
        }
        finally
        {
            this._lock.Release();
        }
    }

    /// <summary>Removes a single binding by its primary key ID.</summary>
    /// <param name="bindingId">Binding identifier.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><see langword="true"/> if deleted; otherwise <see langword="false"/>.</returns>
    public async ValueTask<bool> RemoveByIdAsync(Guid bindingId, CancellationToken cancellationToken = default)
    {
        await this._lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            using var context = this._createContext();
            var rows = (await context.GetAsync<GuildChatBinding>(cancellationToken).ConfigureAwait(false))
                .Where(b => string.Equals(b.Provider, this.Provider, StringComparison.Ordinal))
                .ToList();

            var target = rows.FirstOrDefault(b => b.Id == bindingId);
            if (target is null)
            {
                return false;
            }

            await context.DeleteAsync(target).ConfigureAwait(false);
            rows.Remove(target);
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            this.RebuildCache(rows);
            return true;
        }
        finally
        {
            this._lock.Release();
        }
    }

    private void RebuildCache(IReadOnlyList<GuildChatBinding> rows)
    {
        var byChannel = new Dictionary<ulong, GuildChatBinding>(rows.Count);
        var byGuild = new Dictionary<(Guid, GuildChatScope), GuildChatBinding>(rows.Count);

        foreach (var row in rows)
        {
            if (ulong.TryParse(row.ExternalChannelId, NumberStyles.None, CultureInfo.InvariantCulture, out var channelId))
            {
                byChannel[channelId] = row;
            }

            byGuild[(row.GuildId, row.Scope)] = row;
        }

        Volatile.Write(ref this._byChannel, byChannel);
        Volatile.Write(ref this._byGuildScope, byGuild);
    }
}
