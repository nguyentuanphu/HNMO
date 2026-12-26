// <copyright file="GamePictureSheets.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.GamePictures;

using System.Collections.Frozen;
using System.Globalization;
using System.IO;

/// <summary>
/// Which monsters, skills and maps have a picture, and where it is in its sheet. The sheets and the lists are made by
/// <c>client/web/tools/make-admin-pictures.mjs</c> with the web game's own drawing code.
/// </summary>
public static class GamePictureSheets
{
    /// <summary>The number of pictures in one row of a sheet.</summary>
    public const int Columns = 24;

    private static readonly Lazy<FrozenDictionary<int, int>> Monsters = new(() => Read("monsters"));

    private static readonly Lazy<FrozenDictionary<int, int>> Skills = new(() => Read("skills"));

    private static readonly Lazy<FrozenDictionary<int, int>> Maps = new(() => Read("maps"));

    private static readonly Lazy<FrozenDictionary<int, int>> MapFiles = new(ReadMapFiles);

    /// <summary>Gets the position of a picture in its sheet.</summary>
    /// <param name="kind">The kind; items and maps have a file of their own for each picture.</param>
    /// <param name="number">The number.</param>
    /// <returns>The column and the row; <see langword="null"/> without a picture.</returns>
    public static (int Column, int Row)? Find(GamePictureKind kind, int number)
    {
        var sheet = kind switch
        {
            GamePictureKind.Npc or GamePictureKind.Monster => Monsters.Value,
            GamePictureKind.Skill => Skills.Value,
            GamePictureKind.Map => Maps.Value,
            _ => null,
        };
        return sheet is not null && sheet.TryGetValue(number, out var index) ? (index % Columns, index / Columns) : null;
    }

    /// <summary>Gets the file number of a map's picture, or <see langword="null"/> when the map has no picture.</summary>
    /// <param name="number">The map number.</param>
    /// <returns>The canonical file number for <c>map_&lt;number&gt;.webp</c>, or <see langword="null"/>.</returns>
    public static int? MapFileNumber(int number) => MapFiles.Value.TryGetValue(number, out var file) ? file : null;

    private static readonly Lazy<FrozenDictionary<(int Group, int Number), ItemPictureCut>> Items = new(ReadItems);

    /// <summary>Finds where the drawing stands inside the picture of an item.</summary>
    /// <param name="group">The item's group.</param>
    /// <param name="number">The item's number.</param>
    /// <returns>The cut; <see langword="null"/>, when the item has no picture.</returns>
    public static ItemPictureCut? FindItem(int group, int number) => Items.Value.TryGetValue((group, number), out var cut) ? cut : null;

    private static FrozenDictionary<(int Group, int Number), ItemPictureCut> ReadItems() => ReadLines("items")
        .Select(line => Array.ConvertAll(line.Split(' '), part => int.Parse(part, CultureInfo.InvariantCulture)))
        .ToFrozenDictionary(part => (part[0], part[1]), part => new ItemPictureCut(part[2], part[3], part[4], part[5], part[6], part[7]));

    private static FrozenDictionary<int, int> Read(string name) => ReadLines(name)
        .Select((line, index) => (Number: int.Parse(line.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0], CultureInfo.InvariantCulture), Index: index))
        .ToFrozenDictionary(entry => entry.Number, entry => entry.Index);

    private static FrozenDictionary<int, int> ReadMapFiles() => ReadLines("maps")
        .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        .ToFrozenDictionary(
            parts => int.Parse(parts[0], CultureInfo.InvariantCulture),
            parts => int.Parse(parts.Length > 1 ? parts[1] : parts[0], CultureInfo.InvariantCulture));

    private static string[] ReadLines(string name)
    {
        using var stream = typeof(GamePictureSheets).Assembly.GetManifestResourceStream($"GamePictures.{name}.list")
            ?? throw new FileNotFoundException($"The list of the {name} pictures is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
