// <copyright file="ICastleSiegeNpc.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CastleSiege;

/// <summary>An NPC which the castle siege has set up.</summary>
public interface ICastleSiegeNpc
{
    /// <summary>Gets what the siege knows about it.</summary>
    CastleSiegeNpcRuntime Runtime { get; }
}
