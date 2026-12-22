// <copyright file="IdReferenceHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json.Serialization;

/// <summary>Uses the same <see cref="IdReferenceResolver"/> for everything which is read or written with it.</summary>
public class IdReferenceHandler : ReferenceHandler, IIdReferenceHandler
{
    /// <inheritdoc />
    public ReferenceResolver Current { get; } = new IdReferenceResolver();

    /// <inheritdoc />
    public override ReferenceResolver CreateResolver() => this.Current;
}
