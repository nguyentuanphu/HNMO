// <copyright file="ItemExchangeController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Threading;
using HNMO.DataModel.Configuration.Items;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations.ItemExchange;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>Exports item exchange JSON with non-blocking concurrency guard (§6).</summary>
[ApiController]
[Route("api/item-exchange")]
[Authorize(Policy = AdminPolicies.Operator)]
public sealed class ItemExchangeController(Func<IEnumerable<ItemDefinition>>? itemSource = null) : ControllerBase
{
    private readonly SemaphoreSlim _exportGate = new(1, 1);

    /// <summary>Exports the item exchange catalog, returning <c>429</c> with <c>Retry-After: 1</c> if another export is running (§6).</summary>
    /// <returns>The JSON file or 429.</returns>
    [HttpGet("export")]
    public IActionResult Export()
    {
        if (!this._exportGate.Wait(0))
        {
            this.Response.Headers.RetryAfter = "1";
            return this.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        try
        {
            var items = itemSource?.Invoke() ?? [];
            var bytes = ItemExchangeExport.BuildJsonBytes(items);
            return this.File(bytes, "application/json", "item-exchange.json");
        }
        finally
        {
            this._exportGate.Release();
        }
    }
}
