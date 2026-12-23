// <copyright file="IHasClientMachineId.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>Something which knows the machine of its client.</summary>
public interface IHasClientMachineId
{
    /// <summary>Gets the identifier of the machine, or <c>null</c> if it's unknown.</summary>
    string? ClientMachineId { get; }
}
