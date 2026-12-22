// <copyright file="ErrtelSlot.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An Errtel which is set into a pentagram.
/// </summary>
/// <param name="ItemNumber">The item number of the Errtel.</param>
/// <param name="Element">The element.</param>
/// <param name="Options">The options in stored order. An index can occur more than once.</param>
public sealed record ErrtelSlot(short ItemNumber, byte Element, IReadOnlyList<ErrtelOption> Options);
