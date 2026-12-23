// <copyright file="ICastleSiegeSwitchInfoPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>Shows who stands on a switch of the crown.</summary>
public interface ICastleSiegeSwitchInfoPlugIn : IViewPlugIn
{
    /// <summary>Shows one of the switches.</summary>
    /// <param name="switchInfo">The switch.</param>
    /// <returns>The task.</returns>
    ValueTask ShowSwitchInfoAsync(CastleSiegeSwitchInfo switchInfo);
}
