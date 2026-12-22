// <copyright file="MultipleSourceReferenceResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json.Serialization;

/// <summary>Asks several resolvers for an object. New objects are added to the main one only.</summary>
/// <param name="mainResolver">The resolver which is asked first.</param>
/// <param name="fallbackResolvers">The resolvers which are asked after it, in their order.</param>
public class MultipleSourceReferenceResolver(ReferenceResolver mainResolver, params ReferenceResolver[] fallbackResolvers) : ReferenceResolver
{
    /// <inheritdoc />
    public override void AddReference(string referenceId, object value) => mainResolver.AddReference(referenceId, value);

    /// <inheritdoc />
    public override string GetReference(object value, out bool alreadyExists) => mainResolver.GetReference(value, out alreadyExists);

    /// <inheritdoc />
    /// <returns>The object, or <c>null</c> if no resolver knows it.</returns>
    public override object ResolveReference(string referenceId)
        => mainResolver.ResolveReference(referenceId)
           ?? fallbackResolvers.Select(x => x.ResolveReference(referenceId)).FirstOrDefault(x => x is not null)!;
}
