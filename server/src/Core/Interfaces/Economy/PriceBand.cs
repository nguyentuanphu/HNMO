// <copyright file="PriceBand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Classifies a proposed listing price relative to the rolling median price.</summary>
public enum PriceBand
{
    /// <summary>Proposed price is below the normal lower band (&lt; 98% of median by default).</summary>
    BelowBand = 0,

    /// <summary>Proposed price is within the normal band (98%..125% of median by default).</summary>
    Normal = 1,

    /// <summary>Proposed price is elevated above the normal band (&gt; 125%..200% of median by default).</summary>
    Elevated = 2,

    /// <summary>Proposed price spikes sharply above the elevated band (&gt; 200% of median by default).</summary>
    Spike = 3,

    /// <summary>Not enough valid historical samples exist to compute a reliable median.</summary>
    InsufficientHistory = 4,
}
