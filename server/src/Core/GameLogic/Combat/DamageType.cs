// <copyright file="DamageType.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The types of damage.
/// </summary>
public enum DamageType
{
    /// <summary>Physical damage, also of every attack without a skill.</summary>
    Physical,

    /// <summary>Wizardry damage.</summary>
    Wizardry,

    /// <summary>Curse damage.</summary>
    Curse,

    /// <summary>Damage of a Fenrir.</summary>
    Fenrir,
}
