// <copyright file="SpeedHackViolationSeverity.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>How much something is against the rules of speed.</summary>
public enum SpeedHackViolationSeverity
{
    /// <summary>Not at all.</summary>
    None,

    /// <summary>It can also be a bad connection.</summary>
    Soft,

    /// <summary>It happened too often.</summary>
    Reject,
}
