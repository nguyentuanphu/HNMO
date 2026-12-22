// <copyright file="MiniGameSpawnWave.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

using HNMO.DataModel.Properties;

/// <summary>
/// A wave of monsters of a mini game.
/// </summary>
[Cloneable]
public partial class MiniGameSpawnWave
{
    /// <summary>Gets or sets the number of the wave.</summary>
    public byte WaveNumber { get; set; }

    /// <summary>Gets or sets the description.</summary>
    public LocalizedString Description { get; set; }

    /// <summary>Gets or sets the message.</summary>
    public LocalizedString Message { get; set; }

    /// <summary>Gets or sets the time of the start.</summary>
    public TimeSpan StartTime { get; set; }

    /// <summary>Gets or sets the time of the end.</summary>
    public TimeSpan EndTime { get; set; }

    /// <inheritdoc />
    public override string ToString() => string.Format(Resources.WaveSummary, this.WaveNumber, this.Description);
}
