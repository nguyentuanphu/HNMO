// <copyright file="AdminResourceNotFoundException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Thrown when a requested admin resource cannot be found.</summary>
/// <param name="message">The error message.</param>
/// <param name="paramName">The parameter name identifying the resource.</param>
public sealed class AdminResourceNotFoundException(string message, string paramName)
    : ArgumentException(message, paramName);
