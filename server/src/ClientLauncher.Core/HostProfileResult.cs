// <copyright file="HostProfileResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Result returned by <see cref="HostProfileLoader.Load"/>.
/// </summary>
/// <param name="Status">Load outcome status.</param>
/// <param name="Profile">Parsed profile when <see cref="HostProfileStatus.Loaded"/>; otherwise <c>null</c>.</param>
/// <param name="ErrorMessage">Diagnostic error text when <see cref="HostProfileStatus.Invalid"/>.</param>
public sealed record HostProfileResult(
    HostProfileStatus Status,
    HostProfile? Profile,
    string? ErrorMessage = null);
