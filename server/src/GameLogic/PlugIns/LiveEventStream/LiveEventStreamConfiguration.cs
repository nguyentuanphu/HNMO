// <copyright file="LiveEventStreamConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.LiveEventStream;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// Per-season settings for the read-only live event map stream (Row 81).
/// <b>Off by default.</b> Signed-in viewers only, no chat, no hidden GM names.
/// </summary>
public sealed class LiveEventStreamConfiguration
{
    /// <summary>Gets or sets a value indicating whether the read-only live event stream is enabled (OFF by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the maximum number of concurrent signed-in viewers allowed.</summary>
    [Range(1, 500)]
    public int MaxViewers { get; set; } = 50;

    /// <summary>Gets or sets a value indicating whether Blood Castle instances are included in the stream.</summary>
    public bool AllowBloodCastle { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Devil Square instances are included in the stream.</summary>
    public bool AllowDevilSquare { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Chaos Castle instances are included in the stream.</summary>
    public bool AllowChaosCastle { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Illusion Temple instances are included in the stream.</summary>
    public bool AllowIllusionTemple { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Doppelganger instances are included in the stream.</summary>
    public bool AllowDoppelganger { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Kanturu Refinery Tower instances are included in the stream.</summary>
    public bool AllowKanturu { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Imperial Guardian instances are included in the stream.</summary>
    public bool AllowImperialGuardian { get; set; } = true;
}
