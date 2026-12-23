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

    private static FrozenDictionary<int, int> Read(string name)
    {
        using var stream = typeof(GamePictureSheets).Assembly.GetManifestResourceStream($"GamePictures.{name}.list")
            ?? throw new FileNotFoundException($"The list of the {name} pictures is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select((line, index) => (Number: int.Parse(line, CultureInfo.InvariantCulture), Index: index))
            .ToFrozenDictionary(entry => entry.Number, entry => entry.Index);
    }
}
