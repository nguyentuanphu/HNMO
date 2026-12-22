// <copyright file="PentagramElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The elements of pentagrams.
/// </summary>
public enum PentagramElement : byte
{
    /// <summary>No element.</summary>
    Undefined,

    /// <summary>Fire, which has the advantage over darkness.</summary>
    Fire,

    /// <summary>Water, which has the advantage over fire.</summary>
    Water,

    /// <summary>Earth, which has the advantage over water.</summary>
    Earth,

    /// <summary>Wind, which has the advantage over earth.</summary>
    Wind,

    /// <summary>Darkness, which has the advantage over wind.</summary>
    Darkness,
}
