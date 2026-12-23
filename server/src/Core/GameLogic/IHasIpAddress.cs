// <copyright file="IHasIpAddress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Something with the address of its client.</summary>
public interface IHasIpAddress
{
    /// <summary>Gets the address, or <c>null</c> if it's unknown.</summary>
    string? IpAddress { get; }
}
