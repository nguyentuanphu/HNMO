// <copyright file="CastleSiegeUnregistrationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.CastleSiege;

/// <summary>
/// The results of giving up the registration for the castle siege.
/// </summary>
public enum CastleSiegeUnregistrationResult : byte
{
    /// <summary>It failed.</summary>
    Failed,

    /// <summary>It succeeded.</summary>
    Success,

    /// <summary>The guild isn't registered.</summary>
    NotRegistered,

    /// <summary>It isn't the time for it.</summary>
    WrongState,
}
