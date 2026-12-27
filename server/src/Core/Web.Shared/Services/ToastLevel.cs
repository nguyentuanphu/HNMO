// <copyright file="ToastLevel.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Severity levels for toast notifications.</summary>
public enum ToastLevel
{
    /// <summary>Informational toast.</summary>
    Info,

    /// <summary>Success toast.</summary>
    Success,

    /// <summary>Warning toast.</summary>
    Warning,

    /// <summary>Error toast.</summary>
    Error,
}
