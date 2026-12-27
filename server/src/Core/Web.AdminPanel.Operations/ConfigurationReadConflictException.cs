// <copyright file="ConfigurationReadConflictException.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

/// <summary>Thrown when a configuration read collides with an active edit.</summary>
/// <param name="innerException">The underlying conflict exception.</param>
public sealed class ConfigurationReadConflictException(InvalidOperationException innerException)
    : Exception("Configuration is being edited. Retry this read after the edit completes.", innerException);
