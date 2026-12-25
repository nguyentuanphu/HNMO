// <copyright file="RaklionWaitingTime.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Raklion;

using System.Globalization;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Reads and writes the end of the waiting time after a battle against Selupan. Like the open window of the Kanturu
/// tower, it's stored in the configuration of the plug-in, so it survives a restart of the server.
/// </summary>
internal static class RaklionWaitingTime
{
    /// <summary>
    /// Parses the stored value.
    /// </summary>
    /// <param name="value">The stored value.</param>
    /// <returns>The end of the waiting time, or <c>null</c> if there is none or the value can't be read.</returns>
    public static DateTime? Parse(string? value)
    {
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var result)
            ? result
            : null;
    }

    /// <summary>
    /// Stores the end of the waiting time, both live and persisted. When it can't be persisted, only the restart
    /// survival is affected.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="live">The live definition of the event.</param>
    /// <param name="endsAtUtc">The end of the waiting time, or <c>null</c> to clear it.</param>
    /// <param name="logger">The logger.</param>
    public static async ValueTask StoreAsync(IGameContext gameContext, RaklionEventDefinition live, DateTime? endsAtUtc, ILogger logger)
    {
        var value = endsAtUtc?.ToString("O", CultureInfo.InvariantCulture);
        live.HatcheryClosedUntilUtc = value;
        try
        {
            using var context = gameContext.PersistenceContextProvider.CreateNewContext();
            var typeId = typeof(RaklionPlugIn).GUID;
            var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).FirstOrDefault();
            if (gameConfiguration?.PlugInConfigurations.FirstOrDefault(c => c.TypeId == typeId) is not { } entity)
            {
                logger.LogWarning("Could not find the configuration of the raklion event to store its waiting time.");
                return;
            }

            // The stored row is read and changed, instead of writing the live object, so that settings which are saved
            // in the admin panel at the same time are not lost.
            var referenceHandler = gameContext.PlugInManager.CustomConfigReferenceHandler;
            var persisted = entity.GetConfiguration<RaklionEventDefinition>(referenceHandler) ?? live;
            persisted.HatcheryClosedUntilUtc = value;
            entity.SetConfiguration(persisted, referenceHandler);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Couldn't store the waiting time of the raklion event.");
        }
    }
}
