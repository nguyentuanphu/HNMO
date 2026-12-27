// <copyright file="ObjectExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using HNMO.Persistence;

/// <summary>Identifier and display-name helpers for arbitrary model objects.</summary>
public static class ObjectExtensions
{
    /// <summary>Gets the <see cref="Guid"/> identifier of <paramref name="obj"/>, or <see cref="Guid.Empty"/>.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The identifier.</returns>
    public static Guid GetId(this object obj)
    {
        if (obj is IIdentifiable identifiable)
        {
            return identifiable.Id;
        }

        var idProp = obj.GetType().GetProperty("Id");
        if (idProp?.PropertyType == typeof(Guid) && idProp.GetValue(obj) is Guid id)
        {
            return id;
        }

        return Guid.Empty;
    }

    /// <summary>Gets a human-readable display name for <paramref name="obj"/>.</summary>
    /// <param name="obj">The object.</param>
    /// <returns>The display name.</returns>
    public static string GetName(this object obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        var type = obj.GetType();
        foreach (var propName in new[] { "Name", "Designation", "Caption" })
        {
            var prop = type.GetProperty(propName);
            if (prop?.GetValue(obj)?.ToString() is { Length: > 0 } text)
            {
                return text;
            }
        }

        return obj.ToString() ?? type.Name;
    }
}
