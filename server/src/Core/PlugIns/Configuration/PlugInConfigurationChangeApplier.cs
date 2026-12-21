// <copyright file="PlugInConfigurationChangeApplier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PlugIns
{
    using System;
    using System.Text.Json;

    /// <summary>
    /// Applies hot-reloaded configuration changes and removals to a <see cref="PlugInManager"/>.
    /// </summary>
    public static class PlugInConfigurationChangeApplier
    {
        /// <summary>
        /// Applies an updated <see cref="PlugInConfiguration"/> (or its <see cref="JsonElement"/> representation).
        /// Always configures before transitioning activation state so edits saved while disabled apply immediately when enabled.
        /// </summary>
        /// <param name="plugInManager">The target manager.</param>
        /// <param name="type">The declared configuration entity type.</param>
        /// <param name="id">Fallback plug-in GUID used when <see cref="PlugInConfiguration.TypeId"/> is <see cref="Guid.Empty"/>.</param>
        /// <param name="configuration">The <see cref="PlugInConfiguration"/> or <see cref="JsonElement"/> payload.</param>
        /// <returns><see langword="true"/> if <paramref name="type"/> was handled; otherwise <see langword="false"/>.</returns>
        public static bool ApplyChangedConfiguration(
            this PlugInManager plugInManager,
            Type type,
            Guid id,
            object? configuration)
        {
            ArgumentNullException.ThrowIfNull(plugInManager);
            ArgumentNullException.ThrowIfNull(type);

            if (!typeof(PlugInConfiguration).IsAssignableFrom(type))
            {
                return false;
            }

            var plugInConfiguration = configuration switch
            {
                PlugInConfiguration model => model,
                JsonElement element => element.Deserialize<PlugInConfiguration>(),
                _ => null,
            };

            if (plugInConfiguration is null)
            {
                return false;
            }

            var plugInTypeId = plugInConfiguration.TypeId == Guid.Empty ? id : plugInConfiguration.TypeId;
            var currentlyActive = plugInManager.IsPlugInActive(plugInTypeId);

            plugInManager.ConfigurePlugIn(plugInTypeId, plugInConfiguration);

            if (currentlyActive && !plugInConfiguration.IsActive)
            {
                plugInManager.DeactivatePlugIn(plugInTypeId);
            }
            else if (!currentlyActive && plugInConfiguration.IsActive)
            {
                plugInManager.ActivatePlugIn(plugInTypeId);
            }

            return true;
        }

        /// <summary>
        /// Handles removal of a configuration entity by deactivating the associated plug-in.
        /// </summary>
        /// <param name="plugInManager">The target manager.</param>
        /// <param name="type">The declared configuration entity type.</param>
        /// <param name="id">The removed plug-in GUID.</param>
        /// <returns><see langword="true"/> if <paramref name="type"/> was handled; otherwise <see langword="false"/>.</returns>
        public static bool ApplyRemovedConfiguration(
            this PlugInManager plugInManager,
            Type type,
            Guid id)
        {
            ArgumentNullException.ThrowIfNull(plugInManager);
            ArgumentNullException.ThrowIfNull(type);

            if (!typeof(PlugInConfiguration).IsAssignableFrom(type))
            {
                return false;
            }

            plugInManager.DeactivatePlugIn(id);
            return true;
        }
    }
}
