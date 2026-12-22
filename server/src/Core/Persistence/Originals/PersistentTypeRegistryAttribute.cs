// <copyright file="PersistentTypeRegistryAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Names the registry of the stored types of an assembly.</summary>
/// <param name="registryType">The type of the registry.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
[AttributeUsage(AttributeTargets.Assembly)]
public sealed class PersistentTypeRegistryAttribute(Type registryType) : Attribute
{
    /// <summary>Gets the type of the registry.</summary>
    public Type RegistryType { get; } = registryType;
}
