// <copyright file="ByteArrayDownloadController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Reflection;
using HNMO.DataModel;
using HNMO.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Downloads <c>byte[]</c> properties declared on <c>HNMO.DataModel</c> entities (§2.2).</summary>
[Route("download")]
[Authorize]
public sealed class ByteArrayDownloadController(IPersistenceContextProvider persistenceContextProvider) : Controller
{
    /// <summary>Streams a <c>byte[]</c> property as <c>application/octet-stream</c>.</summary>
    /// <param name="typeString">The full type name in an <c>HNMO*</c> assembly.</param>
    /// <param name="id">The entity identifier.</param>
    /// <param name="propertyName">The <c>byte[]</c> property name.</param>
    /// <returns>The file result, 204 if empty, or 404 if not found.</returns>
    [HttpGet("{typeString}/{id:guid}/{propertyName}")]
    public async Task<IActionResult> DownloadAsync(string typeString, Guid id, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(typeString) || string.IsNullOrWhiteSpace(propertyName))
        {
            return this.BadRequest();
        }

        var type = AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name?.StartsWith("HNMO", StringComparison.Ordinal) is true)
            .Select(a => a.GetType(typeString, throwOnError: false, ignoreCase: false))
            .FirstOrDefault(t => t is not null);

        if (type is null)
        {
            return this.NotFound();
        }

        var prop = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
        if (prop is null
            || prop.PropertyType != typeof(byte[])
            || prop.DeclaringType?.Assembly != typeof(HNMO.DataModel.Configuration.GameMapDefinition).Assembly)
        {
            return this.NotFound();
        }

        using var context = persistenceContextProvider.CreateNewContext();
        var item = await context.GetByIdAsync(id, type).ConfigureAwait(false);
        if (item is null)
        {
            return this.NotFound();
        }

        if (prop.GetValue(item) is not byte[] bytes || bytes.Length == 0)
        {
            return this.NoContent();
        }

        return this.File(bytes, "application/octet-stream", $"{type.Name}_{id}_{propertyName}.bin");
    }
}
