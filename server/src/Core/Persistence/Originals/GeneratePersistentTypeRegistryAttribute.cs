// <copyright file="GeneratePersistentTypeRegistryAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Makes the generator write a registry of the stored types.</summary>
/// <param name="targetNamespace">The namespace of the stored types.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public sealed class GeneratePersistentTypeRegistryAttribute(string targetNamespace) : Attribute
{
    /// <summary>Gets the namespace of the stored types.</summary>
    public string TargetNamespace { get; } = targetNamespace;
}
