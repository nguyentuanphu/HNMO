// <copyright file="MiniGameConstants.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization;

/// <summary>What all mini games of the default data have in common.</summary>
public static class MiniGameConstants
{
    /// <summary>Gets how long players can enter.</summary>
    public static TimeSpan EnterDuration { get; } = TimeSpan.FromMinutes(5);
}
