// <copyright file="DataUpdateService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Service which applies updates of previously initialized data by a <see cref="IDataInitializationPlugIn"/>.
/// </summary>
public class DataUpdateService
{
    private readonly IPersistenceContextProvider _contextProvider;
    private readonly PlugInManager _plugInManager;

    /// <summary>
    /// Initializes a new instance of the <see cref="DataUpdateService"/> class.
    /// </summary>
    /// <param name="contextProvider">The context provider.</param>
    /// <param name="plugInManager">The plug in manager.</param>
    public DataUpdateService(IPersistenceContextProvider contextProvider, PlugInManager plugInManager)
    {
        this._contextProvider = contextProvider;
        this._plugInManager = plugInManager;
    }

    /// <summary>
    /// Occurs when updates have been installed.
    /// </summary>
    public event AsyncEventHandler? UpdatesInstalled;

    /// <summary>
    /// Gets the updates which the last <see cref="ApplyUpdatesAsync"/> did not apply because they found the data in a state
    /// they must not change (see <see cref="ConfigurationUpdateBlockedException"/>). They changed nothing, are not marked
    /// as installed and are offered again by the next start.
    /// </summary>
    public IReadOnlyList<ConfigurationUpdateBlockedException> BlockedUpdates { get; private set; } = [];

    /// <summary>
    /// Determines the available updates which are not installed yet,
    /// or which are installed in a previous version.
    /// </summary>
    /// <returns>The available plugins.</returns>
    /// <exception cref="System.InvalidOperationException">The plugin manager is not initialized.</exception>
    public async ValueTask<IReadOnlyCollection<IConfigurationUpdatePlugIn>> DetermineAvailableUpdatesAsync()
    {
        using var context = this._contextProvider.CreateNewContext();
        var installedVersions = await GetInstalledVersionsAsync(context).ConfigureAwait(false);
        var pending = await this.DeterminePendingUpdatesAsync(context, installedVersions).ConfigureAwait(false);
        return OrderByDependencies(pending, installedVersions);
    }

    /// <summary>
    /// Determines the available updates (see <see cref="DetermineAvailableUpdatesAsync()"/>) which are mandatory,
    /// in the order in which they are applied.
    /// </summary>
    /// <remarks>
    /// Only the dependencies of the mandatory updates are checked, so the optional updates can't prevent anything here.
    /// A mandatory update which depends on an optional update, or on an update which isn't available (e.g. a disabled one),
    /// is left out, so the operator decides about it on the admin panel, as on a new database (see <see cref="NewDatabaseUpdates"/>).
    /// </remarks>
    /// <returns>The available mandatory updates.</returns>
    /// <exception cref="System.InvalidOperationException">No data is installed.</exception>
    public async ValueTask<IReadOnlyList<IConfigurationUpdatePlugIn>> DetermineMandatoryUpdatesAsync()
    {
        using var context = this._contextProvider.CreateNewContext();
        var installedVersions = await GetInstalledVersionsAsync(context).ConfigureAwait(false);
        var pending = await this.DeterminePendingUpdatesAsync(context, installedVersions).ConfigureAwait(false);
        var mandatoryByKey = pending.Where(update => update.IsMandatory).ToDictionary(update => update.Key);

        // Leaving out an update can leave out the updates which depend on it, so this repeats until nothing is left out.
        bool leftOut;
        do
        {
            var unsatisfied = mandatoryByKey.Values
                .Where(update => !update.DependsOn.All(dependency => IsDependencySatisfied(dependency, installedVersions, mandatoryByKey)))
                .Select(update => update.Key)
                .ToList();
            unsatisfied.ForEach(key => mandatoryByKey.Remove(key));
            leftOut = unsatisfied.Count > 0;
        }
        while (leftOut);

        return OrderByDependencies(mandatoryByKey.Values.ToList(), installedVersions);
    }

    /// <summary>
    /// Gets the installed versions and installation dates of all configuration updates, by update key.
    /// </summary>
    /// <returns>A dictionary of the installed versions and installation dates by update key.</returns>
    public async ValueTask<IReadOnlyDictionary<Guid, (int Version, DateTime? InstalledAt)>> GetInstalledUpdatesAsync()
    {
        using var context = this._contextProvider.CreateNewContext();
        return (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Where(up => up.InstalledAt is not null)
            .GroupBy(up => up.Key)
            .ToDictionary(group => group.Key, group => (group.Max(up => up.Version), group.Max(up => up.InstalledAt)));
    }

    /// <summary>
    /// Applies the updates asynchronous.
    /// </summary>
    /// <param name="updates">The updates. They are validated and ordered by their dependencies before anything is applied, so callers may pass a partial or unordered selection.</param>
    /// <param name="progress">The progress provider. Reports the progress back to the caller.</param>
    public async ValueTask ApplyUpdatesAsync(IReadOnlyList<IConfigurationUpdatePlugIn> updates, IProgress<(Guid CurrentUpdatingKey, bool IsCompleted)> progress)
    {
        using var context = this._contextProvider.CreateNewContext();
        var installedVersions = await GetInstalledVersionsAsync(context).ConfigureAwait(false);
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var orderedUpdates = OrderByDependencies(updates, installedVersions);
        var updateStates = await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false);
        var updateState = updateStates.FirstOrDefault() ?? context.CreateNew<ConfigurationUpdateState>();
        var blocked = new List<ConfigurationUpdateBlockedException>();
        this.BlockedUpdates = blocked;
        var blockedKeys = new HashSet<Guid>();
        foreach (var update in orderedUpdates)
        {
            if (HasBlockedDependency(update, installedVersions, blockedKeys))
            {
                blockedKeys.Add(update.Key);
                continue;
            }

            progress.Report((update.Key, false));
            try
            {
                if (update is IUpdatePreflight preflight)
                {
                    await preflight.PreflightAsync(this._contextProvider, gameConfiguration).ConfigureAwait(false);
                }

                // The update's changes, the version marker and the state are saved together by the one save below.
                await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
            }
            catch (ConfigurationUpdateBlockedException ex)
            {
                // Thrown before the update changed anything and before it wrote its marker: it stays pending.
                blocked.Add(ex);
                blockedKeys.Add(update.Key);
                continue;
            }

            updateState.InitializationKey = update.DataInitializationKey;
            await context.SaveChangesAsync().ConfigureAwait(false);
            progress.Report((update.Key, true));
        }

        progress.Report((Guid.Empty, true));
        this.UpdatesInstalled?.SafeInvokeAsync();
    }

    /// <summary>
    /// Orders the pending updates by their dependencies. Independent updates are ordered by <see cref="IConfigurationUpdatePlugIn.UpdatedAt"/>.
    /// </summary>
    /// <remarks>
    /// A version bump is ordered by its own <see cref="IConfigurationUpdatePlugIn.UpdatedAt"/>,
    /// so it can run after a newer independent update it used to run before.
    /// That is harmless as long as real dependencies are declared with
    /// <see cref="IConfigurationUpdatePlugIn.DependsOn"/>.
    /// </remarks>
    /// <param name="pending">The pending updates.</param>
    /// <param name="installedVersions">The installed versions by update key.</param>
    /// <returns>The ordered updates.</returns>
    internal static IReadOnlyList<IConfigurationUpdatePlugIn> OrderByDependencies(
        IReadOnlyCollection<IConfigurationUpdatePlugIn> pending,
        IReadOnlyDictionary<Guid, int> installedVersions)
    {
        var pendingByKey = pending.ToDictionary(p => p.Key);

        foreach (var plugin in pending)
        {
            var missing = plugin.DependsOn
                .Where(dep => !IsDependencySatisfied(dep, installedVersions, pendingByKey))
                .Select(dep => dep.Key)
                .Distinct()
                .ToList();
            if (missing.Count > 0)
            {
                throw new MissingUpdateDependencyException(plugin, missing);
            }
        }

        var result = new List<IConfigurationUpdatePlugIn>();
        var visited = new HashSet<Guid>();
        var visiting = new HashSet<Guid>();

        void Visit(IConfigurationUpdatePlugIn plugin)
        {
            if (visited.Contains(plugin.Key))
            {
                return;
            }

            if (!visiting.Add(plugin.Key))
            {
                throw new CircularUpdateDependencyException(plugin);
            }

            foreach (var depKey in plugin.DependsOn
                .Select(dependency => dependency.Key)
                .Where(pendingByKey.ContainsKey))
            {
                Visit(pendingByKey[depKey]);
            }

            visiting.Remove(plugin.Key);
            visited.Add(plugin.Key);
            result.Add(plugin);
        }

        foreach (var plugin in pending.OrderBy(p => p.UpdatedAt).ThenBy(p => p.Key))
        {
            Visit(plugin);
        }

        return result;
    }

    /// <summary>Checks whether the database is an empty or interrupted first-start schema safe for auto-recovery.</summary>
    /// <param name="context">The persistence context.</param>
    /// <returns>The <see cref="EmptySchemaRecoveryDecision"/>.</returns>
    public static ValueTask<EmptySchemaRecoveryDecision> CheckEmptySchemaRecoveryAsync(IContext context) =>
        EmptySchemaRecoveryEvaluator.ProbeAsync(context);

    /// <summary>
    /// Determines the key of the data initialization which created the configuration.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>The key of the <see cref="IDataInitializationPlugIn"/>.</returns>
    internal static async ValueTask<string> DetermineInitializationKeyAsync(IContext context)
    {
        var updateStates = await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false);
        if (updateStates.FirstOrDefault() is { InitializationKey: not null } updateState)
        {
            return updateState.InitializationKey;
        }

        // Now it's getting tricky ...
        var clientDefinitions = await context.GetAsync<GameClientDefinition>().ConfigureAwait(false);
        var orderedClients = clientDefinitions.OrderBy(c => c.Season).ThenBy(c => c.Episode).ToList();
        if (orderedClients.FirstOrDefault() is not { } clientDefinition)
        {
            throw new InvalidOperationException("No data installed");
        }

        foreach (var candidate in orderedClients)
        {
            var resolved = (candidate.Season, candidate.Episode) switch
            {
                (6, 3) => VersionSeasonSix.DataInitialization.Id,
                (0, 75) => Version075.DataInitialization.Id,
                (0, 95) => Version095d.DataInitialization.Id,
                (0, 97) => Version097d.DataInitialization.Id,
                _ => null,
            };
            if (resolved is not null)
            {
                return resolved;
            }
        }

        throw new InvalidOperationException($"Unknown client version: {clientDefinition}.");
    }

    private static bool HasBlockedDependency(
        IConfigurationUpdatePlugIn update,
        IReadOnlyDictionary<Guid, int> installedVersions,
        IReadOnlySet<Guid> blockedKeys)
    {
        return update.DependsOn.Any(dependency =>
            blockedKeys.Contains(dependency.Key)
            && !(installedVersions.TryGetValue(dependency.Key, out var installedVersion)
                 && (dependency.MinVersion is null || installedVersion >= dependency.MinVersion)));
    }

    private static bool IsDependencySatisfied(
        UpdateDependency dependency,
        IReadOnlyDictionary<Guid, int> installedVersions,
        IReadOnlyDictionary<Guid, IConfigurationUpdatePlugIn> pendingByKey)
    {
        return (installedVersions.TryGetValue(dependency.Key, out var installedVersion)
                && (dependency.MinVersion is null || installedVersion >= dependency.MinVersion))
            || (pendingByKey.TryGetValue(dependency.Key, out var pending)
                && (dependency.MinVersion is null || pending.Version >= dependency.MinVersion));
    }

    private static async ValueTask<IReadOnlyDictionary<Guid, int>> GetInstalledVersionsAsync(IContext context)
    {
        return (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Where(up => up.InstalledAt is not null)
            .GroupBy(up => up.Key)
            .ToDictionary(group => group.Key, group => group.Max(up => up.Version));
    }

    private async ValueTask<IReadOnlyList<IConfigurationUpdatePlugIn>> DeterminePendingUpdatesAsync(IContext context, IReadOnlyDictionary<Guid, int> installedVersions)
    {
        var initializationKey = await DetermineInitializationKeyAsync(context).ConfigureAwait(false);

        var updateStrategyProvider = this._plugInManager.GetStrategyProvider<Guid, IConfigurationUpdatePlugIn>();
        if (updateStrategyProvider is null)
        {
            // it's null when there are no plugins yet ...
            return [];
        }

        return updateStrategyProvider.AvailableStrategies
            .Where(up => up.DataInitializationKey == initializationKey)
            .Where(up => !installedVersions.TryGetValue(up.Key, out var installedVersion) || installedVersion < up.Version)
            .ToList();
    }
}
