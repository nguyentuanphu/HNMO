// <copyright file="IPersistentTypeRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Knows the stored types of an assembly.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public interface IPersistentTypeRegistry
{
    /// <summary>Gets the stored types.</summary>
    IReadOnlyList<PersistentType> Types { get; }
}
