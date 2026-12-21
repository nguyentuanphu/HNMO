// <copyright file="CatalogValidationException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PacketGenerator;

using System;

/// <summary>
/// Exception thrown when a JSON packet catalog violates schema or semantic invariants.
/// </summary>
public sealed class CatalogValidationException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="CatalogValidationException"/> class.
    /// </summary>
    /// <param name="message">The validation failure description.</param>
    public CatalogValidationException(string message)
        : base(message)
    {
    }
}
