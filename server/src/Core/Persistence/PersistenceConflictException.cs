// <copyright file="PersistenceConflictException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The database has certainly not stored the changes, because they conflict with what is stored or with other changes at the same time.</summary>
/// <remarks>
/// A save throws it for rows which were changed or removed meanwhile, for broken constraints (SQL states beginning with 23), and for the
/// SQL states 40001 and 40P01. Any other error means that nobody knows whether the changes were stored.
/// </remarks>
public class PersistenceConflictException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="PersistenceConflictException"/> class.</summary>
    public PersistenceConflictException()
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PersistenceConflictException"/> class.</summary>
    /// <param name="message">The message.</param>
    public PersistenceConflictException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PersistenceConflictException"/> class.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public PersistenceConflictException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
