// <copyright file="SpawnTrigger.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// Tells when monsters appear.
/// </summary>
public enum SpawnTrigger
{
    /// <summary>Automatically.</summary>
    Automatic = 0,

    /// <summary>Automatically during an event.</summary>
    AutomaticDuringEvent = 1,

    /// <summary>Once at the start of an event.</summary>
    OnceAtEventStart = 2,

    /// <summary>Automatically during a wave.</summary>
    AutomaticDuringWave = 3,

    /// <summary>Once at the start of a wave.</summary>
    OnceAtWaveStart = 4,

    /// <summary>Manually for an event.</summary>
    ManuallyForEvent = 5,

    /// <summary>Wandering.</summary>
    Wandering = 6,
}
