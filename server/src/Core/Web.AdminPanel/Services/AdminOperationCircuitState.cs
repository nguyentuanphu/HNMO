// <copyright file="AdminOperationCircuitState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using HNMO.Web.AdminPanel.Operations;

/// <summary>Tracks the current Blazor circuit's <see cref="AdminActor"/> for operation auditing (§1.2).</summary>
public sealed class AdminOperationCircuitState
{
    /// <summary>Gets or sets the active circuit actor, if authenticated.</summary>
    public AdminActor? CurrentActor { get; set; }
}
