// <copyright file="AdminOperationException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;

/// <summary>An operational error whose fixed message is safe to show to a caller.</summary>
/// <param name="message">The safe error message.</param>
/// <param name="kind">The operational error category.</param>
/// <param name="innerException">The original failure for server diagnostics, never returned to a caller.</param>
public sealed class AdminOperationException(string message, AdminOperationErrorKind kind = AdminOperationErrorKind.Conflict, Exception? innerException = null) : Exception(message, innerException)
{
    /// <summary>Gets the operational error category.</summary>
    public AdminOperationErrorKind Kind { get; } = kind;

    internal static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;
}
