// <copyright file="StoredPlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;

/// <summary>Stores the settings of plug-ins which these change by themselves.</summary>
internal static class StoredPlugInSettings
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    /// <summary>Stores the settings of a plug-in.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="plugInType">The plug-in.</param>
    /// <param name="settings">Its settings.</param>
    /// <returns><c>false</c> if the plug-in has no place for settings in the configuration.</returns>
    public static async ValueTask<bool> SaveAsync(IGameContext gameContext, Type plugInType, object settings)
    {
        if (gameContext.Configuration.PlugInConfigurations.FirstOrDefault(x => x.TypeId == plugInType.GUID) is not { } known)
        {
            return false;
        }

        known.SetConfiguration(settings, gameContext.PlugInManager.CustomConfigReferenceHandler);
        using var context = gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        if (await context.GetByIdAsync<PlugInConfiguration>(known.GetId()).ConfigureAwait(false) is { } stored)
        {
            stored.CustomConfiguration = known.CustomConfiguration;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        return true;
    }

    /// <summary>Stores a single value of the settings of a plug-in. What a host has saved meanwhile stays.</summary>
    /// <param name="gameContext">The running game.</param>
    /// <param name="plugInType">The plug-in.</param>
    /// <param name="settings">Its settings, with the value. They only count if none are stored yet.</param>
    /// <param name="name">The name of the value.</param>
    /// <param name="value">The value.</param>
    /// <returns><c>false</c> if it couldn't be stored.</returns>
    public static async ValueTask<bool> SaveValueAsync(IGameContext gameContext, Type plugInType, object settings, string name, string? value)
    {
        if (gameContext.Configuration.PlugInConfigurations.FirstOrDefault(x => x.TypeId == plugInType.GUID) is not { } known)
        {
            return false;
        }

        SetValue(known);
        using var context = gameContext.PersistenceContextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        if (await context.GetByIdAsync<PlugInConfiguration>(known.GetId()).ConfigureAwait(false) is not { } stored)
        {
            return false;
        }

        SetValue(stored);
        return await context.SaveChangesAsync().ConfigureAwait(false);

        void SetValue(PlugInConfiguration configuration)
        {
            if (string.IsNullOrWhiteSpace(configuration.CustomConfiguration))
            {
                configuration.SetConfiguration(settings, gameContext.PlugInManager.CustomConfigReferenceHandler);
                return;
            }

            var values = JsonNode.Parse(configuration.CustomConfiguration)!.AsObject();
            values[name] = value;
            configuration.CustomConfiguration = values.ToJsonString(Indented);
        }
    }
}
