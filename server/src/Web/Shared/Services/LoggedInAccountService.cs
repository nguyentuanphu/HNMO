// <copyright file="LoggedInAccountService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Caching.Memory;

/// <summary>
/// Services for the <see cref="LoggedInAccount"/> page.
/// </summary>
public class LoggedInAccountService : IDataService<LoggedInAccount>, ISupportDataChangedNotification
{
    private const string LookupCacheKey = "LoggedInAccountService.PlayerLookup";

    private static readonly TimeSpan LookupCacheLifetime = TimeSpan.FromSeconds(5);

    private readonly AdminOperationExecutor _executor;

    private readonly ILoginServer _loginServer;
    private readonly IServerProvider _serverProvider;
    private readonly IMemoryCache _cache;

    /// <summary>
    /// Initializes a new instance of the <see cref="LoggedInAccountService"/> class.
    /// </summary>
    /// <param name="loginServer">The login server.</param>
    /// <param name="serverProvider">The server provider.</param>
    /// <param name="executor">The shared audit executor.</param>
    /// <param name="cache">The memory cache.</param>
    public LoggedInAccountService(ILoginServer loginServer, IServerProvider serverProvider, IMemoryCache cache, AdminOperationExecutor executor)
    {
        this._loginServer = loginServer;
        this._serverProvider = serverProvider;
        this._cache = cache;
        this._executor = executor;
    }

    /// <summary>
    /// Event raised when the data has changed.
    /// </summary>
    public event EventHandler? DataChanged;

    /// <summary>
    /// Sets the account offline.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="reason">Optional disconnect reason shown to the player.</param>
    /// <param name="blockMinutes">Optional temporary login block duration in minutes.</param>
    public async Task SetAccountOfflineAsync(LoggedInAccount account, string? reason = null, int blockMinutes = 0)
    {
        await this._executor.ExecuteAsync(
            AdminRoles.Operator,
            "players_set_offline",
            new { account.LoginName, account.Server, reason, blockMinutes },
            async _ =>
            {
                // The session is disconnected first: it saves and only then logs off at the login server. Logging off
                // first let a new login load the character while the old session was still saving it, and the two
                // copies saved over each other. Only an entry which no session owns anymore is logged off here.
                var server = this._serverProvider.Servers.OfType<IGameServer>().FirstOrDefault(s => s.Id == account.Server);
                var disconnected = server is IGameServer gameServer
                    && await (string.IsNullOrWhiteSpace(reason) && blockMinutes <= 0
                        ? gameServer.DisconnectAccountAsync(account.LoginName)
                        : gameServer.DisconnectAccountAsync(account.LoginName, reason, blockMinutes)).ConfigureAwait(false);
                if (!disconnected)
                {
                    await this._loginServer.LogOffAsync(account.LoginName, account.Server).ConfigureAwait(false);
                }

                return true;
            },
            default).ConfigureAwait(false);

        this._cache.Remove(LookupCacheKey);
        this.DataChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public async Task<List<LoggedInAccount>> GetAsync(int offset, int count)
    {
        var snapshot = await this._loginServer.GetSnapshotAsync().ConfigureAwait(false);
        var playerLookup = await this.GetPlayerLookupAsync().ConfigureAwait(false);
        return snapshot
            .Select(entry =>
            {
                if (playerLookup.TryGetValue(entry.Key, out var playerInfo))
                {
                    return new LoggedInAccount(entry.Key, entry.Value, playerInfo.CharacterName, playerInfo.Guild?.Name, playerInfo.PartyMaster, playerInfo.PartySize, playerInfo.Guild?.PersistentId);
                }

                return new LoggedInAccount(entry.Key, entry.Value);
            })
            .OrderPartyGrouped()
            .Skip(offset)
            .Take(count)
            .ToList();
    }

    /// <summary>
    /// Builds a lookup of account login name to character, guild and party info from the in-process game servers.
    /// Empty when the servers run in another process (distributed deployment).
    /// The lookup is cached for a few seconds: building it copies the whole player list of every
    /// game server, while the table only renders one page. External changes (logins, party changes)
    /// become visible with a short delay; the service's own mutations invalidate the cache.
    /// </summary>
    private async Task<Dictionary<string, PlayerInfo>> GetPlayerLookupAsync()
    {
        if (this._cache.TryGetValue<Dictionary<string, PlayerInfo>>(LookupCacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        var result = new Dictionary<string, PlayerInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var context in this._serverProvider.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context))
        {
            var players = await context.GetPlayersAsync().ConfigureAwait(false);
            foreach (var player in players)
            {
                if (player is OfflinePlayer { IsTemplatePlayer: true } or OfflinePlayer { Account.IsBot: true })
                {
                    // Bot accounts never log in at all. Offline sessions of real accounts keep them logged in, so
                    // their character is shown like the one of a player.
                    continue;
                }

                var loginName = player.Account?.LoginName;
                if (string.IsNullOrEmpty(loginName))
                {
                    continue;
                }

                var (partyMaster, partySize) = PartyDisplay.From(player.Party);
                result.TryAdd(loginName, new PlayerInfo(player.SelectedCharacter?.Name, partyMaster, partySize, player.GuildStatus?.GuildId));
            }
        }

        var guildIds = result.Values.Select(v => v.GuildId).OfType<uint>().ToList();
        var guilds = await GuildNames.ResolveAsync(GuildNames.FindServer(this._serverProvider), guildIds).ConfigureAwait(false);
        foreach (var key in result.Keys.ToList())
        {
            var info = result[key];
            if (info.GuildId is { } guildId)
            {
                result[key] = info with { Guild = guilds.GetValueOrDefault(guildId) };
            }
        }

        this._cache.Set(LookupCacheKey, result, LookupCacheLifetime);
        return result;
    }

    private sealed record PlayerInfo(string? CharacterName, string? PartyMaster, int PartySize, uint? GuildId, GuildNames.GuildInfo? Guild = null);
}
