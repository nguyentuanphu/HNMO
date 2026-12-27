// <copyright file="OfflineWhispersConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;

/// <summary>Configuration for <see cref="OfflineWhispersPlugIn"/>.</summary>
public class OfflineWhispersConfiguration
{
    /// <summary>Gets or sets the maximum number of waiting whispers per receiver.</summary>
    [Range(1, 200)]
    public int MaximumPerReceiver { get; set; } = 20;

    /// <summary>Gets or sets the maximum age in days for waiting whispers.</summary>
    [Range(1, 90)]
    public int MaximumAgeDays { get; set; } = 7;

    /// <summary>Gets or sets the file path which keeps waiting whispers across restarts; empty keeps them in memory only.</summary>
    public string FileName { get; set; } = "../save/offline-whispers.json";
}
