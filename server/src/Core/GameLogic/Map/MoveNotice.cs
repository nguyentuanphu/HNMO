// <copyright file="MoveNotice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Says who is told about a move. What comes into view or leaves it is shown in any case.
/// </summary>
public enum MoveNotice
{
    /// <summary>Everybody who sees the object before and after, and the object itself.</summary>
    Everybody,

    /// <summary>The same, but not the object itself, because its client already knows.</summary>
    OnlyOthers,

    /// <summary>Nobody, because the server only adopts a position.</summary>
    Nobody,
}
