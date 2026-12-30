// <copyright file="PoolBudgetHealthController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Web.AdminPanel.API;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Read-only PostgreSQL 16 connection pool budget diagnostics endpoint for AdminPanel and HVR.
/// </summary>
[Route("admin/health/pg16-pool-budget")]
[Authorize(Policy = AdminPolicies.Administrator)]
public sealed class PoolBudgetHealthController : ControllerBase
{
    private readonly HostSettings _settings;

    /// <summary>Initializes a new instance of the <see cref="PoolBudgetHealthController"/> class.</summary>
    /// <param name="settings">Active host settings.</param>
    public PoolBudgetHealthController(HostSettings settings)
    {
        this._settings = settings;
    }

    /// <summary>Returns the read-only PG16 pool-budget status without any credentials or connection strings.</summary>
    [HttpGet]
    public ActionResult<Pg16PoolBudgetTelemetryDto> Get([FromQuery] int? maxConnections = null)
    {
        var dto = Pg16PoolBudgetTelemetryDto.FromHostSettings(this._settings, maxConnections);
        return this.Ok(dto);
    }
}
