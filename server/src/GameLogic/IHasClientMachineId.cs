// <copyright file="IHasClientMachineId.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Interface for objects that expose a client machine identifier.
/// </summary>
public interface IHasClientMachineId
{
    /// <summary>
    /// Gets the client machine identifier, if known.
    /// </summary>
    string? ClientMachineId { get; }
}
