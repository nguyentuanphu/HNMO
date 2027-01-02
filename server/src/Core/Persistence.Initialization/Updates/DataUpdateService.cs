// <copyright file="DataUpdateService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using Nito.AsyncEx;

/// <summary>Finds and installs the updates of the data of a database.</summary>
/// <param name="contextProvider">The provider of contexts.</param>
/// <param name="plugInManager">The manager which has the updates.</param>
/// <remarks>
/// One instance must not install twice at the same time. When an update throws <see cref="ConfigurationUpdateBlockedException"/>,
/// subsequent updates whose <see cref="IConfigurationUpdatePlugIn.DependsOn"/> transitively reference it are skipped and recorded in
/// <see cref="BlockedUpdates"/> unless a sufficient version of the prerequisite is already installed.
/// Unconfirmed: a save which didn't work ends the call like any other error.
/// </remarks>
public class DataUpdateService(IPersistenceContextProvider contextProvider, PlugInManager plugInManager)
{
    /// <summary>Is raised after each call of <see cref="ApplyUpdatesAsync"/> which came to its end.</summary>
    public event AsyncEventHandler? UpdatesInstalled;

    /// <summary>Gets the updates which couldn't run in the last call of <see cref="ApplyUpdatesAsync"/>.</summary>
    public IReadOnlyList<ConfigurationUpdateBlockedException> BlockedUpdates { get; private set; } = [];

    /// <summary>Finds all updates which the database doesn't have, or only in an older version.</summary>
    /// <returns>The updates in their order.</returns>
    /// <exception cref="InvalidOperationException">The database has no data, or its version is unknown.</exception>
    public async ValueTask<IReadOnlyList<IConfigurationUpdatePlugIn>> DetermineAvailableUpdatesAsync()
    {
        var (pending, installed) = await this.FindPendingAsync().ConfigureAwait(false);
        return UpdateOrder.Sort(pending, installed);
    }

    /// <summary>Finds the updates without which the server doesn't start. One which needs something that isn't there is left out.</summary>
    /// <returns>The updates in their order.</returns>
    /// <exception cref="InvalidOperationException">The database has no data, or its version is unknown.</exception>
    public async ValueTask<IReadOnlyList<IConfigurationUpdatePlugIn>> DetermineMandatoryUpdatesAsync()
    {
        var (pending, installed) = await this.FindPendingAsync().ConfigureAwait(false);
        return UpdateOrder.Sort(UpdateOrder.WithoutIncomplete(pending.Where(x => x.IsMandatory), installed), installed);
    }

    /// <summary>Gets the installed updates.</summary>
    /// <returns>The highest version and the last time of the installation, by the key of the update.</returns>
    public async ValueTask<IReadOnlyDictionary<Guid, (int Version, DateTime InstalledAt)>> GetInstalledUpdatesAsync()
    {
        using var context = contextProvider.CreateNewContext();
        return await GetInstalledAsync(context).ConfigureAwait(false);
    }

    /// <summary>Installs updates. Each one is saved on its own.</summary>
    /// <param name="updates">The updates, in any order.</param>
    /// <param name="progress">Gets the key of each update when it begins and when it's installed, and an empty key at the end.</param>
    /// <returns>The task.</returns>
    /// <exception cref="InvalidOperationException">There is no configuration, the updates don't fit together, or one couldn't be saved.</exception>
    public async Task ApplyUpdatesAsync(IReadOnlyCollection<IConfigurationUpdatePlugIn> updates, IProgress<(Guid CurrentUpdatingKey, bool IsCompleted)> progress)
    {
        Dictionary<Guid, int> installed;
        List<IConfigurationUpdatePlugIn> sorted;
        using (var initialContext = contextProvider.CreateNewContext())
        {
            installed = GetVersions(await GetInstalledAsync(initialContext).ConfigureAwait(false));
            _ = (await initialContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            sorted = [.. UpdateOrder.Sort(updates, installed)];
        }

        var blocked = new List<ConfigurationUpdateBlockedException>();
        var blockedKeys = new HashSet<Guid>();
        this.BlockedUpdates = blocked;
        foreach (var update in sorted)
        {
            var blockedDependencies = update.DependsOn
                .Where(x => IsBlockedDependency(x, blockedKeys, installed))
                .Select(x => x.Key)
                .Distinct()
                .ToList();
            if (blockedDependencies.Count > 0)
            {
                blockedKeys.Add(update.Key);
                blocked.Add(new ConfigurationUpdateBlockedException(update.Name, $"Depends on blocked update(s): {string.Join(", ", blockedDependencies)}."));
                continue;
            }

            progress.Report((update.Key, false));
            using var context = contextProvider.CreateNewContext();
            var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
            var state = OrderStates(await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).FirstOrDefault()
                ?? context.CreateNew<ConfigurationUpdateState>();
            try
            {
                if (update is IUpdatePreflight preflight)
                {
                    await preflight.PreflightAsync(contextProvider, configuration).ConfigureAwait(false);
                }

                await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            }
            catch (ConfigurationUpdateBlockedException ex)
            {
                blockedKeys.Add(update.Key);
                blocked.Add(ex);
                continue;
            }

            state.InitializationKey = update.DataInitializationKey;
            if (!await context.SaveChangesAsync().ConfigureAwait(false))
            {
                throw new InvalidOperationException($"The update '{update.Name}' couldn't be saved.");
            }

            progress.Report((update.Key, true));
        }

        progress.Report((Guid.Empty, true));
        if (this.UpdatesInstalled is { } handler)
        {
            await handler().ConfigureAwait(false);
        }
    }

    private static IOrderedEnumerable<ConfigurationUpdateState> OrderStates(IEnumerable<ConfigurationUpdateState> states)
        => states.OrderBy(x => x is IIdentifiable identifiable ? identifiable.Id : Guid.Empty);

    private static bool IsBlockedDependency(UpdateDependency dependency, HashSet<Guid> blockedKeys, IReadOnlyDictionary<Guid, int> installed)
        => blockedKeys.Contains(dependency.Key)
            && !(installed.TryGetValue(dependency.Key, out var version) && version >= (dependency.MinVersion ?? version));

    private static async ValueTask<Dictionary<Guid, (int Version, DateTime InstalledAt)>> GetInstalledAsync(IContext context)
        => (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false))
            .Where(x => x.InstalledAt is not null)
            .GroupBy(x => x.Key)
            .ToDictionary(x => x.Key, x => (x.Max(y => y.Version), x.Max(y => y.InstalledAt!.Value)));

    private static Dictionary<Guid, int> GetVersions(Dictionary<Guid, (int Version, DateTime InstalledAt)> installed) => installed.ToDictionary(x => x.Key, x => x.Value.Version);

    private static async ValueTask<string> GetInitializationKeyAsync(IContext context)
    {
        if (OrderStates(await context.GetAsync<ConfigurationUpdateState>().ConfigureAwait(false)).FirstOrDefault(x => x.InitializationKey is not null) is { InitializationKey: { } key })
        {
            return key;
        }

        var clients = (await context.GetAsync<GameClientDefinition>().ConfigureAwait(false)).OrderBy(x => x.Season).ThenBy(x => x.Episode).ToList();
        if (clients.Count == 0)
        {
            throw new InvalidOperationException("No data installed");
        }

        return clients.Select(x => (x.Season, x.Episode) switch
            {
                (6, 3) => SeasonSixDataInitialization.Id,
                (0, 75) => "0.75",
                (0, 95) => "0.95d",
                (0, 97) => ClassicDataInitialization.Id,
                _ => null,
            }).FirstOrDefault(x => x is not null)
            ?? throw new InvalidOperationException($"Unknown client version: {clients[0]}.");
    }

    private async ValueTask<(List<IConfigurationUpdatePlugIn> Pending, Dictionary<Guid, int> Installed)> FindPendingAsync()
    {
        using var context = contextProvider.CreateNewContext();
        var key = await GetInitializationKeyAsync(context).ConfigureAwait(false);
        var installed = GetVersions(await GetInstalledAsync(context).ConfigureAwait(false));
        var updates = plugInManager.GetStrategyProvider<Guid, IConfigurationUpdatePlugIn>()?.AvailableStrategies ?? [];
        return ([.. updates.Where(x => string.Equals(x.DataInitializationKey, key, StringComparison.OrdinalIgnoreCase) && (!installed.TryGetValue(x.Key, out var version) || version < x.Version))], installed);
    }
}
