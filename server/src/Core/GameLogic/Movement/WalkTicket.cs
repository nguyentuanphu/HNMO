// <copyright file="WalkTicket.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Stands for a walk which a <see cref="Walker"/> has prepared. The default value stands for no walk.
/// </summary>
/// <param name="Number">The number of the walk.</param>
public readonly record struct WalkTicket(long Number);
