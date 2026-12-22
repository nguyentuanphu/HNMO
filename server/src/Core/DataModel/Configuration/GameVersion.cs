// <copyright file="GameVersion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Configuration;

/// <summary>
/// The versions of the game.
/// </summary>
public enum GameVersion
{
    /// <summary>The version is not known.</summary>
    Unknown = 0,

    /// <summary>Version 0.29.</summary>
    Version029 = 2900,

    /// <summary>Version 0.34.</summary>
    Version034 = 3400,

    /// <summary>Version 0.43.</summary>
    Version043 = 4300,

    /// <summary>Version 0.45.</summary>
    Version045 = 4500,

    /// <summary>Version 0.48.</summary>
    Version048 = 4800,

    /// <summary>Version 0.60.</summary>
    Version060 = 6000,

    /// <summary>Version 0.64.</summary>
    Version064 = 6400,

    /// <summary>Version 0.66.</summary>
    Version066 = 6600,

    /// <summary>Version 0.68.</summary>
    Version068 = 6800,

    /// <summary>Version 0.75.</summary>
    Version075 = 7500,

    /// <summary>Version 0.84.</summary>
    Version084 = 8400,

    /// <summary>Version 0.89c.</summary>
    Version089c = 8903,

    /// <summary>Version 0.94b.</summary>
    Version094b = 9402,

    /// <summary>Version 0.95d.</summary>
    Version095d = 9504,

    /// <summary>Version 0.95k.</summary>
    Version095k = 9511,

    /// <summary>Version 0.96y.</summary>
    Version096y = 9625,

    /// <summary>Version 0.97d.</summary>
    Version097d = 9704,

    /// <summary>Version 0.97p.</summary>
    Version097p = 9716,

    /// <summary>Version 0.97r.</summary>
    Version097r = 9718,

    /// <summary>Version 0.98r.</summary>
    Version098r = 9818,

    /// <summary>Version 0.99.</summary>
    Version099 = 9900,

    /// <summary>Version 0.99 G+.</summary>
    Version099GPlus = 9933,

    /// <summary>Version 1.00s.</summary>
    Version100s = 10019,

    /// <summary>Season 1.</summary>
    Season1 = 100000,

    /// <summary>Season 2.</summary>
    Season2 = 200000,

    /// <summary>Season 3, episode 1.</summary>
    Season3Episode1 = 301000,

    /// <summary>Season 3, episode 2.</summary>
    Season3Episode2 = 302000,

    /// <summary>Season 4, episode 1.</summary>
    Season4Episode1 = 401000,

    /// <summary>Season 4, episode 2.</summary>
    Season4Episode2 = 402000,

    /// <summary>Season 5, episode 1.</summary>
    Season5Episode1 = 501000,

    /// <summary>Season 5, episode 2.</summary>
    Season5Episode2 = 502000,

    /// <summary>Season 5, episode 3.</summary>
    Season5Episode3 = 503000,

    /// <summary>Season 5, episode 4.</summary>
    Season5Episode4 = 504000,

    /// <summary>Season 6, episode 1.</summary>
    Season6Episode1 = 601000,

    /// <summary>Season 6, episode 2.</summary>
    Season6Episode2 = 602000,

    /// <summary>Season 6, episode 3.</summary>
    Season6Episode3 = 603000,
}
