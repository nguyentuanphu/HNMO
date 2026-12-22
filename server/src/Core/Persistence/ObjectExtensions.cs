// <copyright file="ObjectExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Globalization;
using HNMO.Interfaces;

/// <summary>Reads what most objects of the model have, without knowing their type.</summary>
public static class ObjectExtensions
{
    private static readonly string[] NameProperties = ["Name", "Caption", "Designation", "Description"];

    /// <summary>Gets the identifier.</summary>
    /// <param name="item">The object.</param>
    /// <returns>The identifier, or an empty one if the object has none.</returns>
    public static Guid GetId(this object item) => item is IIdentifiable identifiable ? identifiable.Id : GetValue(item, "Id") as Guid? ?? Guid.Empty;

    /// <summary>Gets the name in the language of the user interface.</summary>
    /// <param name="item">The object.</param>
    /// <returns>The name.</returns>
    /// <remarks>
    /// Unconfirmed: properties without a text are skipped. The spec also mentions an own text for a quest state and for a constant value,
    /// but not what it says.
    /// </remarks>
    public static string GetName(this object item)
        => NameProperties.Select(x => GetText(GetValue(item, x))).FirstOrDefault(x => !string.IsNullOrEmpty(x)) ?? item.ToString() ?? string.Empty;

    /// <summary>Gets the number.</summary>
    /// <param name="item">The object.</param>
    /// <returns>The number, if the object has one.</returns>
    public static int? GetNumber(this object item) => GetValue(item, "Number") switch
    {
        short number => number,
        ushort number => number,
        byte number => number,
        int number => number,
        _ => null,
    };

    private static object? GetValue(object item, string property) => item.GetType().GetProperties().FirstOrDefault(x => x.Name == property && x.CanRead)?.GetValue(item);

    private static string? GetText(object? value) => value switch
    {
        string text => text,
        LocalizedString text => text.GetTranslation(CultureInfo.CurrentUICulture),
        _ => null,
    };
}
