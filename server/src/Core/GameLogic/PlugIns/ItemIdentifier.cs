// <copyright file="ItemIdentifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The group and the number of a kind of item.</summary>
/// <remarks>Unconfirmed: the namespace, and which of the two comes first.</remarks>
/// <param name="Group">The group.</param>
/// <param name="Number">The number.</param>
public readonly record struct ItemIdentifier(byte Group, short Number);
