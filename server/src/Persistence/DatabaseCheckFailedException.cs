// <copyright file="DatabaseCheckFailedException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>
/// Exception thrown when a database existence, emptiness, or configuration check fails
/// (for example due to a connection failure, timeout, authentication error, or server error),
/// so callers never mistake an unreadable database for an absent, empty, or half-built one.
/// </summary>
public sealed class DatabaseCheckFailedException : Exception
{
    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseCheckFailedException"/> class.
    /// </summary>
    /// <param name="message">A safe, credential-free error message describing which check failed.</param>
    public DatabaseCheckFailedException(string message)
        : base(message)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseCheckFailedException"/> class.
    /// </summary>
    /// <param name="message">A safe, credential-free error message describing which check failed.</param>
    /// <param name="innerException">The underlying failure preserved for server-side diagnostics.</param>
    /// <param name="sqlState">The optional PostgreSQL SQLSTATE code extracted from the failure.</param>
    public DatabaseCheckFailedException(string message, Exception innerException, string? sqlState = null)
        : base(message, innerException)
    {
        this.SqlState = sqlState;
    }

    /// <summary>
    /// Gets the PostgreSQL SQLSTATE code extracted from the underlying failure, if any.
    /// </summary>
    public string? SqlState { get; }
}
