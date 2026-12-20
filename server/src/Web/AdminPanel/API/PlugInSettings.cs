// <copyright file="PlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;

    /// <summary>
    /// Reads a plug-in's saved configuration straight from the database (or the shared plug-in settings store
    /// for host/website plug-ins in <see cref="SharedPlugInSettingsCatalog"/>), so that a change in the admin
    /// panel counts at once for the public endpoints.
    /// </summary>
    internal static class PlugInSettings
    {

    /// <summary>
    /// Gets the saved configuration of a plug-in; <c>null</c> when it's deactivated or has none.
    /// </summary>
    /// <typeparam name="T">The configuration type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The configuration of an active plug-in, or <c>null</c>.</returns>
    public static Task<T?> ReadActiveAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, CancellationToken cancellationToken)
        where T : class
        => ReadActiveAsync<T>(contextProvider, plugInType, null, null, null, cancellationToken);

    /// <summary>
    /// Reads the saved settings of an active plug-in; when it's active but its settings were never saved,
    /// <paramref name="defaults"/> gives what the plug-in itself uses then.
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="defaults">The settings of an active plug-in without saved settings, or null for none.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings, or null when the plug-in is off.</returns>
    public static Task<T?> ReadActiveAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, Func<T>? defaults, CancellationToken cancellationToken)
        where T : class
        => ReadActiveAsync(contextProvider, plugInType, defaults, null, null, cancellationToken);

    /// <summary>
    /// Reads the saved settings of an active plug-in after enforcing the runtime Hub/host feature gate for <paramref name="plugInType"/>.
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="defaults">The settings of an active plug-in without saved settings, or null for none.</param>
    /// <param name="featureGate">Optional runtime feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings, or null when the plug-in is off or disabled by feature policy.</returns>
    public static Task<T?> ReadActiveAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, Func<T>? defaults, IHubFeatureGate? featureGate, CancellationToken cancellationToken)
        where T : class
        => ReadActiveAsync(contextProvider, plugInType, defaults, featureGate, null, cancellationToken);

    /// <summary>
    /// Reads the saved settings of an active plug-in, consulting <paramref name="sharedStore"/> (or
    /// <see cref="SharedPlugInSettingsRegistry.Current"/>) first for plug-ins in <see cref="SharedPlugInSettingsCatalog"/>
    /// and falling back to local <see cref="PlugInConfiguration"/> when no shared row exists yet.
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="defaults">The settings of an active plug-in without saved settings, or null for none.</param>
    /// <param name="featureGate">Optional runtime feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="sharedStore">Optional shared plug-in settings store override.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings, or null when the plug-in is off or disabled by feature policy.</returns>
    public static async Task<T?> ReadActiveAsync<T>(
        IPersistenceContextProvider contextProvider,
        Type plugInType,
        Func<T>? defaults,
        IHubFeatureGate? featureGate,
        ISharedPlugInSettingsStore? sharedStore,
        CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            if (FeaturePolicyMap.TryGetFeatureId(plugInType.GUID, out var featureId)
                && !(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(featureId))
            {
                return null;
            }

            var (exists, isActive, settings) = await SharedPlugInSettingsAccess
                .ReadStoredAsync<T>(contextProvider, plugInType, sharedStore, cancellationToken)
                .ConfigureAwait(false);
            if (!exists)
            {
                // A plug-in without a saved row is active (plug-ins are active when registered).
                return defaults?.Invoke();
            }

            if (!isActive)
            {
                return null;
            }

            return settings ?? defaults?.Invoke();
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a plug-in's row straight from the database (not the admin panel's cached configuration, which
    /// can miss a row the game server added after the panel loaded it).
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the row exists, whether it's active, and its settings (null when none were saved).</returns>
    public static Task<(bool Exists, bool IsActive, T? Settings)> ReadStoredAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, CancellationToken cancellationToken)
        where T : class
        => ReadStoredAsync<T>(contextProvider, plugInType, null, cancellationToken);

    /// <summary>
    /// Reads a plug-in's stored row, consulting <paramref name="sharedStore"/> (or
    /// <see cref="SharedPlugInSettingsRegistry.Current"/>) first for plug-ins in <see cref="SharedPlugInSettingsCatalog"/>
    /// and falling back to local <see cref="PlugInConfiguration"/> when no shared row exists yet.
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="sharedStore">Optional shared plug-in settings store override.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the row exists, whether it's active, and its settings (null when none were saved).</returns>
    public static Task<(bool Exists, bool IsActive, T? Settings)> ReadStoredAsync<T>(
        IPersistenceContextProvider contextProvider,
        Type plugInType,
        ISharedPlugInSettingsStore? sharedStore,
        CancellationToken cancellationToken)
        where T : class
        => SharedPlugInSettingsAccess.ReadStoredAsync<T>(contextProvider, plugInType, sharedStore, cancellationToken);
}
