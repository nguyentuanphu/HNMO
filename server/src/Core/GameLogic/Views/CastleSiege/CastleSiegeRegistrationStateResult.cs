// <copyright file="CastleSiegeRegistrationStateResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// Whether a guild is registered for the castle siege.
/// </summary>
public enum CastleSiegeRegistrationStateResult : byte
{
    /// <summary>It isn't registered.</summary>
    NotRegistered,

    /// <summary>It's registered.</summary>
    Registered,

    /// <summary>It can't be found out.</summary>
    Unavailable,
}
