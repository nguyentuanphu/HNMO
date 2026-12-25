// <copyright file="HostSettingsEdit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Interfaces;

/// <summary>
/// The host settings while they are edited on a page. It remembers the values as they were read, so that saving writes only what
/// was changed on the page into the settings which are stored at that moment.
/// </summary>
internal sealed class HostSettingsEdit
{
    private static readonly IReadOnlyList<PropertyInfo> Values =
    [
        .. typeof(HostSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property is { CanRead: true, SetMethod.IsPublic: true }
                && property.GetCustomAttribute<JsonIgnoreAttribute>() is null
                && property.GetCustomAttribute<JsonExtensionDataAttribute>() is null),
    ];

    private readonly Dictionary<string, string> _read;

    /// <summary>Initializes a new instance of the <see cref="HostSettingsEdit"/> class.</summary>
    /// <param name="settings">The settings as they were read. Later changes of the object don't matter.</param>
    public HostSettingsEdit(HostSettings settings) =>
        this._read = Values.ToDictionary(property => property.Name, property => Describe(property, settings));

    /// <summary>Writes what was changed on the page into other settings.</summary>
    /// <param name="page">The settings on the page.</param>
    /// <param name="stored">The settings which are stored now; everything else in them stays.</param>
    /// <returns><paramref name="stored"/>.</returns>
    public HostSettings WriteInto(HostSettings page, HostSettings stored)
    {
        foreach (var property in Values.Where(property => Describe(property, page) != this._read[property.Name]))
        {
            property.SetValue(stored, property.GetValue(page));
        }

        return stored;
    }

    /// <summary>Takes one value as read, because it was saved on its own.</summary>
    /// <param name="name">The name of the value.</param>
    /// <param name="stored">The settings which were saved.</param>
    public void Accept(string name, HostSettings stored) => this._read[name] = Describe(Values.Single(property => property.Name == name), stored);

    private static string Describe(PropertyInfo property, HostSettings settings) => JsonSerializer.Serialize(property.GetValue(settings), property.PropertyType);
}
