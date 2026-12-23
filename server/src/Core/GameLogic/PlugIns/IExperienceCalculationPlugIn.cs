// <copyright file="IExperienceCalculationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;

/// <summary>Can change the experience of a kill, before it is drawn.</summary>
[Guid("35B0F1F6-EE79-4C0E-9C5C-6A9E0F8DCB70")]
[PlugInPoint("Experience calculation", "Can change the experience of a kill.")]
public interface IExperienceCalculationPlugIn
{
    /// <summary>Is called for each player who gets experience for a kill.</summary>
    /// <param name="args">The experience, which can be changed.</param>
    /// <returns>The task.</returns>
    ValueTask CalculateExperienceAsync(ExperienceCalculationArgs args);
}
