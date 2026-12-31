// <copyright file="MissingPlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup;

using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;
using Nito.AsyncEx.Synchronous;

/// <summary>
/// Gives plug-ins which are already in the database their default settings, when a new version adds some to them.
/// </summary>
internal static class MissingPlugInSettings
{
    /// <summary>
    /// Fills the empty settings and saves them.
    /// </summary>
    /// <param name="configurations">The plug-in configurations of the database.</param>
    /// <param name="typesWithDefaults">The plug-in types which have default settings, by their id.</param>
    /// <param name="settingsContext">The context of <paramref name="configurations"/>.</param>
    /// <param name="contextProvider">The provider of the context for the game configuration.</param>
    /// <param name="createDefault">Creates the default settings of one plug-in.</param>
    public static void Fill(
        IEnumerable<PlugInConfiguration> configurations,
        IReadOnlyDictionary<Guid, Type> typesWithDefaults,
        IContext settingsContext,
        IPersistenceContextProvider contextProvider,
        Action<Type, PlugInConfiguration, GameConfiguration?> createDefault)
    {
        var missing = configurations.Where(c => string.IsNullOrWhiteSpace(c.CustomConfiguration) && typesWithDefaults.ContainsKey(c.TypeId)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        // The context of the settings only knows the plug-in configurations: loading the game configuration with it fails.
        using var gameConfigurationContext = contextProvider.CreateNewContext();
        var gameConfiguration = gameConfigurationContext.GetAsync<GameConfiguration>().AsTask().WaitAndUnwrapException().FirstOrDefault();
        missing.ForEach(c => createDefault(typesWithDefaults[c.TypeId], c, gameConfiguration));
        _ = settingsContext.SaveChangesAsync().AsTask().WaitAndUnwrapException();
    }

    /// <summary>
    /// Writes the default settings of a plug-in into its configuration.
    /// </summary>
    /// <param name="plugInType">The type of the plug-in, which implements <see cref="ISupportDefaultCustomConfiguration"/>.</param>
    /// <param name="configuration">The configuration of the plug-in.</param>
    /// <param name="gameConfiguration">The game configuration; null, when there is none yet.</param>
    /// <param name="referenceHandler">The reference handler for objects of the game configuration.</param>
    public static void SetDefault(Type plugInType, PlugInConfiguration configuration, GameConfiguration? gameConfiguration, ReferenceHandler referenceHandler)
    {
        var plugIn = (ISupportDefaultCustomConfiguration)Activator.CreateInstance(plugInType)!;
        if (plugIn is NpcTalkPlugInBase && gameConfiguration is not null && referenceHandler is ByDataSourceReferenceHandler { DataSource: { } dataSource })
        {
            // The settings refer to the NPC. At the start of the server nothing has loaded the data source yet, so writing the
            // reference failed and the NPC never answered.
            _ = dataSource.GetOwnerAsync(gameConfiguration.GetId()).AsTask().WaitAndUnwrapException();
        }

        var defaults = plugIn is NpcTalkPlugInBase npcTalk && gameConfiguration is not null
            ? npcTalk.CreateDefaultConfig(gameConfiguration)
            : plugIn.CreateDefaultConfig();
        configuration.SetConfiguration(defaults, referenceHandler);
    }
}
