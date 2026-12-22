// <copyright file="IWeatherStatusUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.World;

/// <summary>
/// Shows the weather.
/// </summary>
public interface IWeatherStatusUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows the current weather.</summary>
    /// <param name="weather">The kind of weather.</param>
    /// <param name="variation">The variation of this weather.</param>
    /// <returns>The task.</returns>
    ValueTask ShowWeatherAsync(byte weather, byte variation);
}
