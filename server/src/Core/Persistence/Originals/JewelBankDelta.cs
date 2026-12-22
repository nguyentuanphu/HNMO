// <copyright file="JewelBankDelta.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>A change of the jewels of an account.</summary>
/// <param name="JewelKey">The kind of the jewel.</param>
/// <param name="Delta">The change.</param>
/// <param name="Capacity">The highest number.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record JewelBankDelta(string JewelKey, int Delta, int Capacity);
