// <copyright file="CastleSiegeManagementService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;

/// <summary>
/// Provides the administration panel with safe access to in-process Castle Siege game servers.
/// </summary>
/// <remarks>
/// Runtime Castle Siege state is not transported over the public administration API. Therefore this service
/// intentionally only exposes game servers that provide their local <see cref="IGameServerContext"/>.
/// </remarks>
public sealed class CastleSiegeManagementService
{
    private readonly IServerProvider _serverProvider;

    /// <summary>
    /// Initializes a new instance of the <see cref="CastleSiegeManagementService"/> class.
    /// </summary>
    /// <param name="serverProvider">The provider of manageable servers.</param>
    public CastleSiegeManagementService(IServerProvider serverProvider)
    {
        this._serverProvider = serverProvider;
    }

    /// <summary>
    /// Gets the game servers which can provide direct Castle Siege runtime access. There is one siege for all game
    /// servers of the season, so it's only the one which runs it. All are returned as long as none of them runs it.
    /// </summary>
    /// <returns>The available game servers.</returns>
    public IReadOnlyList<CastleSiegeManagementGameServer> AvailableGameServers
    {
        get
        {
            var servers = this._serverProvider.Servers
                .OfType<IGameServer>()
                .Where(server => server is IGameServerContextProvider)
                .OrderBy(server => server.Id)
                .ToList();
            var running = servers.Where(server => RunsTheSiege(((IGameServerContextProvider)server).Context)).ToList();
            return (running.Count > 0 ? running : servers)
                .Select(server => new CastleSiegeManagementGameServer(server.Id, server.Description))
                .ToList();
        }
    }

    /// <summary>
    /// Gets the current Castle Siege snapshot for a game server.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <returns>The status result.</returns>
    public async ValueTask<CastleSiegeManagementSnapshotResult> GetSnapshotAsync(int gameServerId)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        if (administration is null || context is null)
        {
            return new(null, error);
        }

        var snapshot = await administration.GetSnapshotAsync(context).ConfigureAwait(false);
        return snapshot is null
            ? new(null, CastleSiegeAdministrationError.NotInitialized)
            : new(snapshot, CastleSiegeAdministrationError.None);
    }

    /// <summary>
    /// Requests a Castle Siege state transition.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <param name="state">The requested state.</param>
    /// <returns>The operation result.</returns>
    public ValueTask<CastleSiegeAdministrationResult> ForceStateAsync(int gameServerId, CastleSiegeState state)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return ValueTask.FromResult(administration is null || context is null
            ? CastleSiegeAdministrationResult.Failed(error)
            : administration.ForceState(context, state));
    }

    /// <summary>
    /// Assigns the castle to a guild.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <param name="guildName">The guild name.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> SetOwnerAsync(int gameServerId, string guildName)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.SetOwnerAsync(context, guildName);
    }

    /// <summary>
    /// Clears registrations and resets the current Castle Siege cycle.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> ResetCycleAsync(int gameServerId)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.ResetCycleAsync(context);
    }

    /// <summary>
    /// Updates the Castle Siege tax rates.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <param name="chaosTax">The Chaos Machine tax percentage.</param>
    /// <param name="storeTax">The personal-store tax percentage.</param>
    /// <param name="huntTax">The Land of Trials entrance fee.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> SetTaxesAsync(
        int gameServerId,
        byte chaosTax,
        byte storeTax,
        int huntTax)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.SetTaxesAsync(context, chaosTax, storeTax, huntTax);
    }

    /// <summary>
    /// Clears the accumulated Castle Siege tribute.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> ClearTributeAsync(int gameServerId)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.ClearTributeAsync(context);
    }

    /// <summary>
    /// Removes one Castle Siege guild registration.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <param name="guildId">The persistent guild identifier.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> RemoveRegistrationAsync(int gameServerId, Guid guildId)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.RemoveRegistrationAsync(context, guildId);
    }

    /// <summary>
    /// Updates the Castle Siege reward item, guild scores, and minimum participation time.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <param name="rewardItemGroup">The reward item group, or <see langword="null"/> for no item reward.</param>
    /// <param name="rewardItemNumber">The reward item number, or <see langword="null"/> for no item reward.</param>
    /// <param name="guildScoreCastleSiege">The guild score awarded to the winning guild.</param>
    /// <param name="guildScoreCastleSiegeMembers">The guild score awarded to winning alliance member guilds.</param>
    /// <param name="participantRewardMinSeconds">The minimum participation time in seconds for the item reward.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> SetRewardsAsync(
        int gameServerId,
        byte? rewardItemGroup,
        short? rewardItemNumber,
        int guildScoreCastleSiege,
        int guildScoreCastleSiegeMembers,
        int participantRewardMinSeconds)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.SetRewardsAsync(
                context,
                rewardItemGroup,
                rewardItemNumber,
                guildScoreCastleSiege,
                guildScoreCastleSiegeMembers,
                participantRewardMinSeconds);
    }

    /// <summary>
    /// Switches the Lord's Mix on or off and sets its limit.
    /// </summary>
    /// <param name="gameServerId">The game-server identifier.</param>
    /// <param name="isEnabled">Whether the mix can be used.</param>
    /// <param name="limit">The successful mixes per period; 0 is no limit.</param>
    /// <param name="period">The period of the limit.</param>
    /// <returns>A task that represents the asynchronous operation.</returns>
    public ValueTask<CastleSiegeAdministrationResult> SetLordsMixAsync(int gameServerId, bool isEnabled, int limit, LordsMixLimitPeriod period)
    {
        var (administration, context, error) = this.Resolve(gameServerId);
        return administration is null || context is null
            ? ValueTask.FromResult(CastleSiegeAdministrationResult.Failed(error))
            : administration.SetLordsMixAsync(context, isEnabled, limit, period);
    }

    private static bool RunsTheSiege(IGameServerContext? context)
        => context?.PlugInManager
            .GetActivePlugInsOf<IPeriodicTaskPlugIn>()
            .OfType<CastleSiegePlugIn>()
            .FirstOrDefault()
            ?.GetContext(context)
            ?.IsRunningOn(context) is true;

    private (CastleSiegeAdministration? Administration, IGameServerContext? Context, CastleSiegeAdministrationError Error) Resolve(int gameServerId)
    {
        var server = this._serverProvider.Servers
            .OfType<IGameServer>()
            .FirstOrDefault(candidate => candidate.Id == gameServerId);
        if (server is null)
        {
            return (null, null, CastleSiegeAdministrationError.GameServerUnavailable);
        }

        if (server is not IGameServerContextProvider contextProvider)
        {
            return (null, null, CastleSiegeAdministrationError.AllInOneDeploymentRequired);
        }

        var plugIn = contextProvider.Context.PlugInManager
            .GetActivePlugInsOf<IPeriodicTaskPlugIn>()
            .OfType<CastleSiegePlugIn>()
            .FirstOrDefault();
        return plugIn is null
            ? (null, contextProvider.Context, CastleSiegeAdministrationError.PlugInInactive)
            : (new CastleSiegeAdministration(plugIn), contextProvider.Context, CastleSiegeAdministrationError.None);
    }
}
