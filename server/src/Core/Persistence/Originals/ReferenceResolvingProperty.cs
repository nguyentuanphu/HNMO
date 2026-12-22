// <copyright file="ReferenceResolvingProperty.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

/// <summary>Describes a property which is read from JSON.</summary>
/// <param name="JsonName">The name in the JSON.</param>
/// <param name="ValueType">The type of the value, or of one object of the collection.</param>
/// <param name="IsCollection">If set to <c>true</c>, it is a collection.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public sealed record ReferenceResolvingProperty(string JsonName, Type ValueType, bool IsCollection);
