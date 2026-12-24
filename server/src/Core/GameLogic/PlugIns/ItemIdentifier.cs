// <copyright file="ItemIdentifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

/// <summary>The group and the number of a kind of item.</summary>
/// <remarks>Unconfirmed: the namespace, and that the number comes first.</remarks>
/// <param name="Number">The number; <c>null</c> for the whole group.</param>
/// <param name="Group">The group.</param>
public readonly record struct ItemIdentifier(short? Number, byte Group);
