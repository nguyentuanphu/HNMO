// <copyright file="PentagramItemState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pentagram;

/// <summary>Persisted snapshot of a single pentagram item's element, grade, and mounted Errtels.</summary>
public sealed class PentagramItemState
{
    /// <summary>Gets or sets the element byte value matching <see cref="PentagramElement"/>.</summary>
    public byte Element { get; set; }

    /// <summary>Gets or sets the grade controlling usable Errtel socket count.</summary>
    public int Grade { get; set; }

    /// <summary>Gets or sets the canonical <see cref="ErrtelSlotText"/> representation of mounted Errtels.</summary>
    public string? Errtels { get; set; }
}
