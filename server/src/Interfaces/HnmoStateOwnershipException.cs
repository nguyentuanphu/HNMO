// <copyright file="HnmoStateOwnershipException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>This program isn't the one which keeps the data, see <see cref="HnmoStateOwnership"/>; nothing was saved.</summary>
/// <param name="message">What the host can do, in English and Vietnamese.</param>
public sealed class HnmoStateOwnershipException(string message) : InvalidOperationException(message);
