// <copyright file="MapPlaceProperties.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.Web.Shared.Components.EasyForm;
using Microsoft.AspNetCore.Components.Forms;

/// <summary>
/// The numbers of settings which together are one place on a map: "HomeX1", "HomeY1", "HomeX2" and "HomeY2" are an area,
/// "LmsArenaX" and "LmsArenaY" a single place, and the map is the number with the nearest name ("LmsArenaMapNumber",
/// else "MapNumber").
/// </summary>
internal sealed partial class MapPlaceProperties
{
    /// <summary>The words for the places which the game's settings have, and whether a safe zone or a blocked field is fine there.</summary>
    private static readonly Dictionary<string, (string En, string Vi, bool AllowSafeZone, bool AllowBlocked)> KnownPlaces = new(StringComparer.Ordinal)
    {
        ["Area"] = ("Area where it appears", "Vùng xuất hiện", false, false),
        ["Ceremony"] = ("Place of the wedding", "Nơi làm lễ cưới", true, false),
        ["Home"] = ("Where arena characters appear", "Nơi nhân vật đấu trường xuất hiện", true, false),
        ["LmsArena"] = ("Where the last man standing fight starts", "Nơi bắt đầu trận sinh tử", false, false),
        ["LmsReturn"] = ("Where players go after the fight", "Nơi người chơi về sau trận đấu", true, false),
        ["RoyaleCentre"] = ("Middle of the battle royale zone", "Tâm vùng đấu sinh tồn", true, true),
        ["Target"] = ("Place where players arrive", "Nơi người chơi đến", true, false),
        ["TeamA"] = ("Where team A starts", "Nơi xuất phát của đội A", true, false),
        ["TeamB"] = ("Where team B starts", "Nơi xuất phát của đội B", true, false),
    };

    private readonly string _stem;
    private readonly PropertyInfo _map;
    private readonly PropertyInfo[] _numbers;

    private MapPlaceProperties(string stem, PropertyInfo map, PropertyInfo[] numbers)
    {
        this._stem = stem;
        this._map = map;
        this._numbers = numbers;
    }

    /// <summary>Gets the names of the properties which are shown by the one field.</summary>
    public IEnumerable<string> Names => this._numbers.Select(property => property.Name);

    /// <summary>Gets a value indicating whether it is an area with two corners.</summary>
    public bool IsArea => this._numbers.Length == 4;

    /// <summary>Gets a value indicating whether the place can be in a safe zone.</summary>
    public bool AllowSafeZone => !KnownPlaces.TryGetValue(this._stem, out var known) || known.AllowSafeZone;

    /// <summary>Gets a value indicating whether the place can be on a blocked field.</summary>
    public bool AllowBlocked => KnownPlaces.TryGetValue(this._stem, out var known) && known.AllowBlocked;

    /// <summary>Finds the place to which a property belongs.</summary>
    /// <param name="property">The property.</param>
    /// <param name="shown">The properties which are shown in the form.</param>
    /// <returns>The place; <see langword="null"/> when the property is no part of one, or when a part of it isn't shown.</returns>
    public static MapPlaceProperties? Find(PropertyInfo property, IReadOnlyCollection<PropertyInfo> shown)
    {
        if (property.PropertyType != typeof(byte) || NameRegex().Match(property.Name) is not { Success: true } match)
        {
            return null;
        }

        var stem = match.Groups["stem"].Value;
        string[] names = match.Groups["corner"].Length == 0
            ? [$"{stem}X", $"{stem}Y"]
            : [$"{stem}X1", $"{stem}Y1", $"{stem}X2", $"{stem}Y2"];
        var numbers = names
            .Select(name => shown.FirstOrDefault(other => other.Name == name && other.PropertyType == typeof(byte) && other.SetMethod is { IsPublic: true }))
            .OfType<PropertyInfo>()
            .ToArray();
        return numbers.Length == names.Length && FindMap(stem, shown) is { } map ? new MapPlaceProperties(stem, map, numbers) : null;
    }

    /// <summary>Gets the label of the field.</summary>
    /// <param name="model">The settings.</param>
    /// <returns>The label in the page's language.</returns>
    public string GetLabel(object model)
    {
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
        if (KnownPlaces.TryGetValue(this._stem, out var known))
        {
            return isVi ? known.Vi : known.En;
        }

        var place = isVi ? "Vị trí trên bản đồ" : "Place on the map";
        if (this._stem.Length == 0)
        {
            return place;
        }

        // "Balgass goal X" is the caption of the first number, "Balgass goal" the place.
        var caption = FieldCaption.Get(new FieldIdentifier(model, this._numbers[0].Name)).TrimEnd('1', ' ').TrimEnd('X', ' ');
        return $"{place}: {caption}";
    }

    /// <summary>Gets the number of the map.</summary>
    /// <param name="model">The settings.</param>
    /// <returns>The number.</returns>
    public int GetMapNumber(object model) => Convert.ToInt32(this._map.GetValue(model), CultureInfo.InvariantCulture);

    /// <summary>Gets the stored place.</summary>
    /// <param name="model">The settings.</param>
    /// <returns>The place.</returns>
    public MapPlace GetPlace(object model)
    {
        var values = this._numbers.Select(property => (byte)property.GetValue(model)!).ToArray();
        return values.Length == 4 ? new MapPlace(values[0], values[1], values[2], values[3]) : new MapPlace(values[0], values[1]);
    }

    /// <summary>Stores a chosen place.</summary>
    /// <param name="model">The settings.</param>
    /// <param name="place">The place.</param>
    public void SetPlace(object model, MapPlace place)
    {
        byte[] values = [place.X, place.Y, place.X2, place.Y2];
        for (var i = 0; i < this._numbers.Length; i++)
        {
            this._numbers[i].SetValue(model, values[i]);
        }
    }

    private static PropertyInfo? FindMap(string stem, IReadOnlyCollection<PropertyInfo> shown)
    {
        var words = WordRegex().Matches(stem).Select(match => match.Value).ToList();
        for (var count = words.Count; count >= 0; count--)
        {
            var name = string.Concat(words.Take(count)) + "MapNumber";
            if (shown.FirstOrDefault(property => property.Name == name && (property.PropertyType == typeof(short) || property.PropertyType == typeof(int) || property.PropertyType == typeof(ushort) || property.PropertyType == typeof(byte))) is { } map)
            {
                return map;
            }
        }

        return null;
    }

    [GeneratedRegex("^(?<stem>.*)[XY](?<corner>[12]?)$", RegexOptions.CultureInvariant)]
    private static partial Regex NameRegex();

    [GeneratedRegex("[A-Z][^A-Z]*", RegexOptions.CultureInvariant)]
    private static partial Regex WordRegex();
}
