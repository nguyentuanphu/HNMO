// <copyright file="PlayerViews.Weather.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.GameLogic.Views.World;

/// <summary>The weather which the client is told.</summary>
internal sealed partial class PlayerViews : IWeatherStatusUpdatePlugIn
{
    /// <inheritdoc />
    public ValueTask ShowWeatherAsync(byte weather, byte variation) => this.Write($"weather {weather}/{variation}");
}
