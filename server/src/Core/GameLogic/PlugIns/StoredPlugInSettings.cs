// <copyright file="StoredPlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;

/// <summary>Stores the settings of plug-ins which these change by themselves.</summary>
internal static class StoredPlugInSettings
{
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
}
