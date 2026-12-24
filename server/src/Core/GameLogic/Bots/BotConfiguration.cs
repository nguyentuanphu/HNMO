// <copyright file="BotConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>The settings of the bots.</summary>
/// <remarks>Missing: everything else about the bots; it comes with them.</remarks>
public class BotConfiguration
{
    /// <summary>Gets or sets a value indicating whether bots count in the number of players which the server list and the host see.</summary>
    public bool IncludeBotsInLoadIndicators { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether bots leave bosses and golden monsters to the players.</summary>
    public bool ForbidBossAndGoldenTargets { get; set; } = true;
}
