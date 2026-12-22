// <copyright file="DatabaseCheckFailedException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The database couldn't be asked. Who throws it must not put a name or a password into the message.</summary>
/// <param name="message">The message.</param>
/// <param name="innerException">The cause.</param>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public class DatabaseCheckFailedException(string message, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Gets the error code of the database, if there is one.</summary>
    public string? SqlState { get; init; }
}
