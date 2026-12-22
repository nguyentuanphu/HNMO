// <copyright file="CastleSiegeMarkRegistrationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The results of handing in marks for the castle siege.
/// </summary>
public enum CastleSiegeMarkRegistrationResult : byte
{
    /// <summary>It failed.</summary>
    Failed = 0,

    /// <summary>The mark was counted.</summary>
    Success = 1,

    /// <summary>The guild isn't registered.</summary>
    GuildNotRegistered = 2,

    /// <summary>It's the wrong item.</summary>
    IncorrectItem = 3,
}
