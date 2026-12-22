// <copyright file="IIdentifiable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>An object with an identifier.</summary>
public interface IIdentifiable
{
    /// <summary>Gets or sets the identifier.</summary>
    Guid Id { get; set; }
}
