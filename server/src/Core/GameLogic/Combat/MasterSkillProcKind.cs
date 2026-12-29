// <copyright file="MasterSkillProcKind.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Proc effect categories produced by master tree skills and Blood Howling.</summary>
public enum MasterSkillProcKind
{
    /// <summary>No extra proc.</summary>
    None = 0,

    /// <summary>Brief stun preventing movement and actions.</summary>
    Stun = 1,

    /// <summary>Brief hold/freeze rooting the target in place.</summary>
    Hold = 2,

    /// <summary>Temporary slow reducing movement speed.</summary>
    Slow = 3,

    /// <summary>Knocks the target back to an adjacent walkable tile.</summary>
    Pushback = 4,

    /// <summary>Applies periodic bleeding damage over time.</summary>
    Bleed = 5,

    /// <summary>Drains health back to the attacker.</summary>
    Drain = 6,
}
