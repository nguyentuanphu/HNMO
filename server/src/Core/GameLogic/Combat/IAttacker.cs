// <copyright file="IAttacker.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Somebody on a map who can attack.
/// </summary>
public interface IAttacker : ILocateable, ICombatant;
