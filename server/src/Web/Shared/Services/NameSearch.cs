// <copyright file="NameSearch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Globalization;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>Finds things by their name in every language, with or without the Vietnamese accents.</summary>
public static class NameSearch
{
    /// <summary>Determines whether a name has all words of a search.</summary>
    /// <param name="name">The name in all languages.</param>
    /// <param name="search">The search text.</param>
    /// <returns><see langword="true"/> when one language's name has every word.</returns>
    public static bool Matches(LocalizedString name, string? search)
    {
        var words = Fold(search).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length == 0
            || Contains(name.ValueInNeutralLanguage, words)
            || name.GetTranslations().Any(translation => Contains(translation.Value, words));
    }

    /// <summary>Determines whether the name of an object has all words of a search.</summary>
    /// <param name="item">The object.</param>
    /// <param name="search">The search text.</param>
    /// <returns><see langword="true"/> when one of its names has every word.</returns>
    public static bool Matches(object item, string? search) => item switch
    {
        ItemDefinition definition => Matches(definition.Name, search),
        MonsterDefinition monster => Matches(monster.Designation, search),
        GameMapDefinition map => Matches(map.Name, search),
        Skill skill => Matches(skill.Name, search),
        _ => false,
    } || Contains(item.GetName(), Fold(search).Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static bool Contains(string? text, string[] words)
    {
        var folded = Fold(text);
        return words.All(word => folded.Contains(word, StringComparison.Ordinal));
    }

    private static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var letter in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(letter is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(letter));
            }
        }

        return builder.ToString();
    }
}
