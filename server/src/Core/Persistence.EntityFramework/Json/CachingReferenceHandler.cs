// <copyright file="CachingReferenceHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Json;

using System.Text.Json.Serialization;
using HNMO.Persistence.Json;

/// <summary>Uses the same resolver for everything which is read with it.</summary>
/// <param name="sharedObjects">Knows objects which were read before, for example the ones of the configuration. New objects aren't added to it.</param>
public class CachingReferenceHandler(ReferenceResolver? sharedObjects = null) : ReferenceHandler, IIdReferenceHandler
{
    /// <inheritdoc />
    public ReferenceResolver Current { get; } = sharedObjects is null ? new IdReferenceResolver() : new MultipleSourceReferenceResolver(new IdReferenceResolver(), sharedObjects);

    /// <inheritdoc />
    public override ReferenceResolver CreateResolver() => this.Current;
}
