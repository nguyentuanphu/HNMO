// <copyright file="ChatSpamGuardConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;

/// <summary>Configuration for <see cref="ChatSpamGuardPlugIn"/>.</summary>
public class ChatSpamGuardConfiguration
{
    /// <summary>Gets or sets how often the same text may be sent within <see cref="RepeatSeconds"/>; 0 disables repeat checking.</summary>
    [Range(0, 100)]
    public int MaximumRepeats { get; set; } = 3;

    /// <summary>Gets or sets the time window in seconds for <see cref="MaximumRepeats"/>.</summary>
    [Range(1, 3600)]
    public int RepeatSeconds { get; set; } = 10;

    /// <summary>Gets or sets how many chat lines may be sent within <see cref="LineSeconds"/>; 0 disables rate checking.</summary>
    [Range(0, 100)]
    public int MaximumLines { get; set; } = 8;

    /// <summary>Gets or sets the time window in seconds for <see cref="MaximumLines"/>.</summary>
    [Range(1, 3600)]
    public int LineSeconds { get; set; } = 5;
}
