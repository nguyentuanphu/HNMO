// <copyright file="CrywolfBallista.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>A ballista which shoots into the fortress.</summary>
/// <remarks>Unconfirmed: the names. Without the real places there is none by default.</remarks>
public class CrywolfBallista
{
    /// <summary>Gets or sets the column where it stands.</summary>
    public byte X { get; set; }

    /// <summary>Gets or sets the row where it stands.</summary>
    public byte Y { get; set; }

    /// <summary>Gets or sets the column at which it aims.</summary>
    public byte TargetX { get; set; }

    /// <summary>Gets or sets the row at which it aims.</summary>
    public byte TargetY { get; set; }
}
