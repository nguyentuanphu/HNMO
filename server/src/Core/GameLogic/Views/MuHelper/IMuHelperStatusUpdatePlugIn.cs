// <copyright file="IMuHelperStatusUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.MuHelper;

/// <summary>
/// Shows whether the helper is running.
/// </summary>
public interface IMuHelperStatusUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows that it has started.</summary>
    /// <returns>The task.</returns>
    ValueTask StartAsync();

    /// <summary>Shows that it has stopped.</summary>
    /// <returns>The task.</returns>
    ValueTask StopAsync();

    /// <summary>Shows how much money it has cost.</summary>
    /// <param name="money">The amount.</param>
    /// <returns>The task.</returns>
    ValueTask ConsumeMoneyAsync(uint money);
}
