// <copyright file="GameObjectChoice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.GamePictures;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;

/// <summary>One thing of the season's game which a host can choose.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Group">The item group; 0 for everything else.</param>
/// <param name="Number">The number which the settings store.</param>
/// <param name="Name">The name in all languages.</param>
/// <param name="Detail">What tells it from others with the same name, such as the level or the map.</param>
/// <param name="IsActive">Whether the season uses it now.</param>
public sealed record GameObjectChoice(GamePictureKind Kind, int Group, int Number, LocalizedString Name, string Detail, bool IsActive)
{
    /// <summary>Gets the Vietnamese name on a Vietnamese page, else the English one; other languages aren't offered.</summary>
    public string DisplayName =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" && this.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) is { Length: > 0 } name
            ? name
            : this.Name.ValueInNeutralLanguage;

    /// <summary>Gets the English name on a Vietnamese page, else the Vietnamese one; empty when it is the same.</summary>
    public string OtherName
    {
        get
        {
            var isVietnamese = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi";
            var other = isVietnamese ? this.Name.ValueInNeutralLanguage : this.Name.GetTranslation(CultureInfo.GetCultureInfo("vi"), false);
            return string.Equals(other, this.DisplayName, StringComparison.OrdinalIgnoreCase) ? string.Empty : other ?? string.Empty;
        }
    }

    /// <summary>Finds what a stored number stands for.</summary>
    /// <param name="configuration">The season's game configuration.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="group">The item group.</param>
    /// <param name="number">The number.</param>
    /// <returns>The thing; <see langword="null"/> when this season doesn't have it.</returns>
    public static GameObjectChoice? Find(GameConfiguration configuration, GamePictureKind kind, int group, int number) => kind switch
    {
        GamePictureKind.Item => configuration.Items.Where(item => item.Group == group && item.Number == number).Select(FromItem).FirstOrDefault(),
        GamePictureKind.Npc or GamePictureKind.Monster => configuration.Monsters.Where(monster => monster.Number == number).Select(monster => FromMonster(monster, kind, null)).FirstOrDefault(),
        GamePictureKind.Map => configuration.Maps.Where(map => map.Number == number).OrderBy(map => map.Discriminator).Select(FromMap).FirstOrDefault(),
        GamePictureKind.Skill => configuration.Skills.Where(skill => skill.Number == number).Select(FromSkill).FirstOrDefault(),
        _ => null,
    };

    /// <summary>Gets everything of a kind which this season uses, sorted by name.</summary>
    /// <param name="configuration">The season's game configuration.</param>
    /// <param name="kind">The kind.</param>
    /// <returns>The choices.</returns>
    public static List<GameObjectChoice> GetAll(GameConfiguration configuration, GamePictureKind kind)
    {
        IEnumerable<GameObjectChoice> all = kind switch
        {
            GamePictureKind.Item => configuration.Items.Select(FromItem),
            GamePictureKind.Npc => FromMonsters(configuration, kind, monster => monster.ObjectKind != NpcObjectKind.Monster),
            GamePictureKind.Monster => FromMonsters(configuration, kind, monster => monster.ObjectKind == NpcObjectKind.Monster),
            GamePictureKind.Map => configuration.Maps.OrderBy(map => map.Discriminator).DistinctBy(map => map.Number).Select(FromMap),
            GamePictureKind.Skill => configuration.Skills.DistinctBy(skill => skill.Number).Select(FromSkill),
            _ => [],
        };
        return all
            .Where(choice => choice.IsActive && choice.DisplayName.Length > 0)
            .OrderBy(choice => choice.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(choice => choice.Group).ThenBy(choice => choice.Number)
            .ToList();
    }

    private static IEnumerable<GameObjectChoice> FromMonsters(GameConfiguration configuration, GamePictureKind kind, Func<MonsterDefinition, bool> filter)
    {
        var places = configuration.Maps
            .SelectMany(map => map.MonsterSpawns.Select(spawn => (spawn.MonsterDefinition?.Number, map.Name)))
            .Where(place => place.Number is not null)
            .GroupBy(place => place.Number!.Value, place => place.Name.ToString() ?? string.Empty)
            .ToDictionary(group => group.Key, group => group.Distinct().ToList());
        return configuration.Monsters.Where(filter).DistinctBy(monster => monster.Number).Select(monster => FromMonster(monster, kind, places.GetValueOrDefault(monster.Number)));
    }

    private static GameObjectChoice FromItem(ItemDefinition item)
    {
        var level = ItemPicker.ItemCatalogueFilter.RequiredLevel(item);
        return new(GamePictureKind.Item, item.Group, item.Number, item.Name, level > 0 ? Level(level) : string.Empty, item.IsActive);
    }

    private static GameObjectChoice FromMonster(MonsterDefinition monster, GamePictureKind kind, List<string>? places)
    {
        var level = monster.ObjectKind == NpcObjectKind.Monster
            ? (int)(monster.Attributes?.FirstOrDefault(attribute => attribute.AttributeDefinition?.Id == Stats.Level.Id)?.Value ?? 0)
            : 0;
        var where = places switch
        {
            null or [] => string.Empty,
            { Count: <= 2 } => string.Join(", ", places),
            _ => $"{places[0]} +{places.Count - 1}",
        };
        return new(kind, 0, monster.Number, monster.Designation, string.Join(" · ", new[] { level > 0 ? Level(level) : string.Empty, where }.Where(text => text.Length > 0)), monster.IsActive);
    }

    private static GameObjectChoice FromMap(GameMapDefinition map) => new(GamePictureKind.Map, 0, map.Number, map.Name, string.Empty, map.IsActive);

    private static GameObjectChoice FromSkill(Skill skill) =>
        new(GamePictureKind.Skill, 0, skill.Number, skill.Name, string.Join(", ", skill.QualifiedCharacters.Take(2).Select(c => c.Name.ToString())) + (skill.QualifiedCharacters.Count > 2 ? $" +{skill.QualifiedCharacters.Count - 2}" : string.Empty), true);

    private static string Level(int level) => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? $"Cấp {level}" : $"Level {level}";
}
