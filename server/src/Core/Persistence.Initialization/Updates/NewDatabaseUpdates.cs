// <copyright file="NewDatabaseUpdates.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using HNMO.DataModel.Configuration;

/// <summary>Installs the updates on a new database.</summary>
public static class NewDatabaseUpdates
{
    /// <summary>
    /// Notes the updates as installed which the first data has already, and runs the others. Optional ones which would have to run stay open, together with those which need them.
    /// </summary>
    /// <param name="context">The context. It isn't saved here.</param>
    /// <param name="configuration">The configuration of the game.</param>
    /// <param name="updates">The updates for the version of the game.</param>
    /// <returns>The task.</returns>
    public static async ValueTask InstallAsync(IContext context, GameConfiguration configuration, IReadOnlyCollection<IConfigurationUpdatePlugIn> updates)
    {
        var included = updates.Where(x => !x.RunsOnNewDatabase).ToList();
        foreach (var update in included)
        {
            UpdateNote.Write(context.CreateNew<ConfigurationUpdate>(), update);
        }

        var others = updates.Where(x => x.RunsOnNewDatabase).ToList();
        var open = others.Where(x => !x.IsMandatory).Select(x => x.Key).ToHashSet();
        while (others.FirstOrDefault(x => !open.Contains(x.Key) && x.DependsOn.Any(y => open.Contains(y.Key))) is { } dependent)
        {
            open.Add(dependent.Key);
        }

        var installed = included.GroupBy(x => x.Key).ToDictionary(x => x.Key, x => x.Max(y => y.Version));
        foreach (var update in UpdateOrder.Sort(others.Where(x => !open.Contains(x.Key)), installed))
        {
            await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        }
    }
}
