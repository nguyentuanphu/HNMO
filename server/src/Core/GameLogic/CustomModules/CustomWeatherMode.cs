// <copyright file="CustomWeatherMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CustomModules;

/// <summary>Visual weather and festival modes supported on maps.</summary>
public enum CustomWeatherMode
{
    /// <summary>No weather overlay.</summary>
    None,

    /// <summary>Snowfall.</summary>
    Snow,

    /// <summary>Rain.</summary>
    Rain,

    /// <summary>Sunset lighting.</summary>
    Sunset,

    /// <summary>Night lighting.</summary>
    Night,

    /// <summary>Festival lanterns.</summary>
    FestivalLanterns,
}
