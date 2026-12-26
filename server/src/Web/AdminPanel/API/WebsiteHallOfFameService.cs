// <copyright file="WebsiteHallOfFameService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

/// <summary>
/// Periodically snapshots the top eligible character into <see cref="WebsiteHallOfFameStore"/>
/// so monthly champions are recorded even when nobody opens the public website.
/// </summary>
public sealed class WebsiteHallOfFameService : BackgroundService
{
    internal static readonly TimeSpan Every = TimeSpan.FromHours(1);

    private const int RankingSize = 20;

    private readonly IDictionary<int, IGameServer> _servers;
    private readonly IPersistenceContextProvider _persistence;
    private readonly Func<TimeZoneInfo> _getServerTimeZone;
    private readonly ILogger<WebsiteHallOfFameService> _logger;
    private readonly WebsiteHallOfFameStore? _store;

    /// <summary>Initializes a new instance of the <see cref="WebsiteHallOfFameService"/> class.</summary>
    /// <param name="servers">The game servers.</param>
    /// <param name="persistence">The persistence context provider.</param>
    /// <param name="getServerTimeZone">Gets the server's configured time zone.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="store">Optional Hall of Fame store override (for tests).</param>
    public WebsiteHallOfFameService(
        IDictionary<int, IGameServer> servers,
        IPersistenceContextProvider persistence,
        Func<TimeZoneInfo> getServerTimeZone,
        ILogger<WebsiteHallOfFameService> logger,
        WebsiteHallOfFameStore? store = null)
    {
        this._servers = servers;
        this._persistence = persistence;
        this._getServerTimeZone = getServerTimeZone;
        this._logger = logger;
        this._store = store;
    }

    /// <summary>Runs one snapshot pass against the running game servers.</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if a champion was recorded; otherwise <c>false</c>.</returns>
    public async Task<bool> RunOnceAsync(DateTime utcNow, CancellationToken cancellationToken)
    {
        var running = this._servers.Values
            .Where(s => s.ServerState == ServerState.Started)
            .OrderBy(s => s.Id)
            .OfType<IGameServerContextProvider>()
            .ToArray();
        if (running.Length == 0)
        {
            return false;
        }

        var configuration = running[0].Context.Configuration;
        using var context = this._persistence.CreateNewPlayerContext(configuration);
        var ranking = await context.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, RankingSize, cancellationToken).ConfigureAwait(false);
        if (ranking.Count == 0)
        {
            return false;
        }

        var owners = await context.ReadRankingOwnersAsync(ranking.Select(r => r.Name), cancellationToken).ConfigureAwait(false);
        var privacy = WebsiteTrackerPrivacyStore.Open();
        var blocked = privacy.ReadOptOuts(owners.Select(owner => owner.Account));
        var visible = owners.GroupBy(owner => owner.Character, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var champion = ranking.FirstOrDefault(entry =>
            visible.TryGetValue(entry.Name, out var owner)
            && WebsiteDetailsController.IsPublicCandidate(entry.Name, owner.Account, owner.State, blocked, true));
        if (champion is null)
        {
            return false;
        }

        var championId = visible.TryGetValue(champion.Name, out var championOwner) && championOwner.CharacterId != Guid.Empty
            ? championOwner.CharacterId
            : (Guid?)null;
        var candidate = new WebsiteHallOfFameStore.HallOfFameCandidate(
            champion.Name,
            champion.CharacterClassName,
            champion.Level,
            champion.MasterLevel,
            champion.Resets,
            championId);
        var timeZone = this._getServerTimeZone();
        if (this._store is not null)
        {
            return this._store.TryRecordMonth(utcNow, candidate, timeZone);
        }

        WebsiteHallOfFameStore.TryRecordCurrentMonthSafely(utcNow, candidate, timeZone);
        return true;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await this.RunOnceAsync(DateTime.UtcNow, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception error)
            {
                this._logger.LogWarning(error, "Could not snapshot the monthly Hall of Fame.");
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                break;
            }
        }
    }
}
