// <copyright file="SaveErrors.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework;

using System.Collections.Generic;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Npgsql;

/// <summary>Decides what the error of a save means (section 4.3 of the persistence-ef spec).</summary>
public static class SaveErrors
{
    /// <summary>Determines whether the same save may succeed a moment later, because a database conflict or deadlock occurred.</summary>
    /// <param name="exception">The error.</param>
    /// <returns><c>true</c>, if it may be tried again.</returns>
    public static bool IsTransient(Exception exception)
    {
        var current = exception is PersistenceConflictException { InnerException: { } cause } ? cause : exception;
        while (current is not null)
        {
            if (current is DbUpdateConcurrencyException
                || current is PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
            {
                return true;
            }

            if (current is DbUpdateException { InnerException: { } inner })
            {
                current = inner;
                continue;
            }

            return false;
        }

        return false;
    }

    /// <summary>Determines whether the database has certainly stored nothing.</summary>
    /// <param name="exception">The error.</param>
    /// <returns><c>true</c>, if nothing was stored. Otherwise nobody knows it, for example when the connection was lost.</returns>
    public static bool IsRejected(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbUpdateConcurrencyException
                || (current is PostgresException { SqlState: { } state }
                    && (state is PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected || state.StartsWith("23", StringComparison.Ordinal))))
            {
                return true;
            }
        }

        return false;
    }
}
