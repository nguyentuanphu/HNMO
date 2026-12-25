// <copyright file="UpdateOrder.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using Dependencies = System.Collections.Generic.IReadOnlyDictionary<System.Guid, int>;

/// <summary>Finds out which updates can run, and in which order.</summary>
internal static class UpdateOrder
{
    /// <summary>Puts updates in their order: what others need comes first, and otherwise the older one.</summary>
    /// <param name="updates">The updates.</param>
    /// <param name="installed">The installed updates with their versions.</param>
    /// <returns>The updates in their order.</returns>
    /// <exception cref="ArgumentException">Two updates have the same key.</exception>
    /// <exception cref="MissingUpdateDependencyException">An update needs one which isn't there.</exception>
    /// <exception cref="CircularUpdateDependencyException">An update needs itself.</exception>
    public static IReadOnlyList<IConfigurationUpdatePlugIn> Sort(IEnumerable<IConfigurationUpdatePlugIn> updates, Dependencies installed)
    {
        var pending = updates.ToDictionary(x => x.Key);
        foreach (var update in pending.Values)
        {
            var missing = update.DependsOn.Where(x => !IsThere(x, installed, pending)).Select(x => x.Key).ToList();
            if (missing.Count > 0)
            {
                throw new MissingUpdateDependencyException(update, missing);
            }
        }

        var result = new List<IConfigurationUpdatePlugIn>();
        var isDone = new Dictionary<Guid, bool>();
        foreach (var update in pending.Values.OrderBy(x => x.UpdatedAt).ThenBy(x => x.Key))
        {
            Visit(update);
        }

        return result;

        void Visit(IConfigurationUpdatePlugIn update)
        {
            if (!isDone.TryAdd(update.Key, false))
            {
                if (!isDone[update.Key])
                {
                    throw new CircularUpdateDependencyException(update);
                }

                return;
            }

            foreach (var dependency in update.DependsOn)
            {
                if (pending.TryGetValue(dependency.Key, out var needed))
                {
                    Visit(needed);
                }
            }

            isDone[update.Key] = true;
            result.Add(update);
        }
    }

    /// <summary>Leaves out each update which needs one that is neither installed nor in the list, until all fit.</summary>
    /// <param name="updates">The updates.</param>
    /// <param name="installed">The installed updates with their versions.</param>
    /// <returns>The updates which can run.</returns>
    public static IEnumerable<IConfigurationUpdatePlugIn> WithoutIncomplete(IEnumerable<IConfigurationUpdatePlugIn> updates, Dependencies installed)
    {
        var result = updates.ToDictionary(x => x.Key);
        while (result.Values.FirstOrDefault(x => x.DependsOn.Any(y => !IsThere(y, installed, result))) is { } incomplete)
        {
            result.Remove(incomplete.Key);
        }

        return result.Values;
    }

    private static bool IsThere(UpdateDependency dependency, Dependencies installed, Dictionary<Guid, IConfigurationUpdatePlugIn> pending)
        => (installed.TryGetValue(dependency.Key, out var version) && version >= (dependency.MinVersion ?? version))
            || (pending.TryGetValue(dependency.Key, out var update) && update.Version >= (dependency.MinVersion ?? update.Version));
}
