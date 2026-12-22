// <copyright file="IIdReferenceHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json.Serialization;

/// <summary>Gives access to the resolver of a reference handler.</summary>
public interface IIdReferenceHandler
{
    /// <summary>Gets the resolver.</summary>
    ReferenceResolver Current { get; }
}
