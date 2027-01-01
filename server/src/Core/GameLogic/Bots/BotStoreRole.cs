// <copyright file="BotStoreRole.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Bot activity role governing personal-store item cap, open duration, and rest pause.</summary>
public enum BotStoreRole
{
    /// <summary>Default role (up to 4 items, 10 min open / 120 min pause).</summary>
    Default = 0,

    /// <summary>Talking role (up to 4 items, 15 min open / 90 min pause).</summary>
    Talking = 1,

    /// <summary>Fighting role (up to 3 items, 8 min open / 150 min pause).</summary>
    Fighting = 2,

    /// <summary>Training role (up to 2 items, 6 min open / 180 min pause).</summary>
    Training = 3,
}
