// <copyright file="AdminOperationException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Represents a structured operational failure in <c>HNMO.Web.AdminPanel.Operations</c>.</summary>
/// <param name="message">The error message.</param>
/// <param name="kind">The error kind.</param>
/// <param name="innerException">The optional inner exception.</param>
public sealed class AdminOperationException(
    string message,
    AdminOperationErrorKind kind = AdminOperationErrorKind.Conflict,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>Gets the structured error kind.</summary>
    public AdminOperationErrorKind Kind { get; } = kind;
}
