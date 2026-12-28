// <copyright file="HnmoBannedWordsFilterPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;

/// <summary>Filters banned and reserved English and Vietnamese words in chat and character/guild names.</summary>
[Guid("7f4b2c91-5a18-4d62-b390-8e2c1d4f09a1")]
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoBannedWordsFilterPlugIn_Name), Description = nameof(PlugInResources.HnmoBannedWordsFilterPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class HnmoBannedWordsFilterPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<HnmoBannedWordsFilterConfiguration>, ISupportDefaultCustomConfiguration
{
    private const int MinimumNameSubstringLength = 4;

    /// <inheritdoc />
    public HnmoBannedWordsFilterConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new HnmoBannedWordsFilterConfiguration();

    /// <summary>Filters a chat message using <see cref="HnmoBannedWordsFilterConfiguration.EnglishWords"/> and <see cref="HnmoBannedWordsFilterConfiguration.VietnameseWords"/> only.</summary>
    /// <param name="sender">The sending player.</param>
    /// <param name="message">The original message.</param>
    /// <param name="filteredMessage">The message to deliver (censored if applicable).</param>
    /// <returns><c>true</c> if the message may be sent; <c>false</c> if blocked.</returns>
    internal bool TryFilterChatMessage(Player sender, string message, out string filteredMessage)
    {
        var settings = this.Configuration ??= new();
        if (!settings.FilterChat
            || string.IsNullOrEmpty(message)
            || (settings.ExemptGameMasters && sender.SelectedCharacter?.CharacterStatus >= CharacterStatus.GameMaster))
        {
            filteredMessage = message;
            return true;
        }

        var (normalized, indexMap) = NormalizeWithMap(message, settings.IgnoreVietnameseDiacritics);
        var mask = new bool[message.Length];
        var matched = false;

        foreach (var word in settings.EnglishWords.Concat(settings.VietnameseWords))
        {
            if (string.IsNullOrWhiteSpace(word))
            {
                continue;
            }

            var normWord = Normalize(word.Trim(), settings.IgnoreVietnameseDiacritics);
            if (normWord.Length == 0)
            {
                continue;
            }

            var wholeOrPrefix = IsWholeOrPrefix(settings, word);
            var pos = 0;
            while ((pos = normalized.IndexOf(normWord, pos, StringComparison.Ordinal)) >= 0)
            {
                if (!wholeOrPrefix || pos == 0 || !char.IsLetterOrDigit(normalized[pos - 1]))
                {
                    matched = true;
                    if (settings.ChatAction == BannedWordChatAction.Block)
                    {
                        sender.ShowMessage(() => sender.GetText("Your message contains a prohibited word.", "Tin nhắn của bạn chứa từ bị cấm."));
                        filteredMessage = string.Empty;
                        return false;
                    }

                    for (var i = pos; i < pos + normWord.Length; i++)
                    {
                        mask[indexMap[i]] = true;
                    }
                }

                pos += Math.Max(1, normWord.Length);
            }
        }

        if (!matched)
        {
            filteredMessage = message;
            return true;
        }

        var chars = message.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (mask[i])
            {
                chars[i] = '*';
            }
        }

        filteredMessage = new(chars);
        return true;
    }

    /// <summary>Checks whether a new character name is allowed.</summary>
    /// <param name="name">The candidate name.</param>
    /// <returns><c>true</c> if allowed.</returns>
    internal bool IsCharacterNameAllowed(string name)
    {
        var settings = this.Configuration ??= new();
        return !settings.FilterCharacterNames || this.IsNameAllowedCore(name, settings);
    }

    /// <summary>Checks whether a new guild name is allowed.</summary>
    /// <param name="name">The candidate name.</param>
    /// <returns><c>true</c> if allowed.</returns>
    internal bool IsGuildNameAllowed(string name)
    {
        var settings = this.Configuration ??= new();
        return !settings.FilterGuildNames || this.IsNameAllowedCore(name, settings);
    }

    private static bool IsWholeOrPrefix(HnmoBannedWordsFilterConfiguration settings, string word)
    {
        foreach (var pair in settings.WordMatchModes)
        {
            if (string.Equals(pair.Key, word, StringComparison.OrdinalIgnoreCase))
            {
                return string.Equals(pair.Value, "WholeOrPrefix", StringComparison.OrdinalIgnoreCase);
            }
        }

        return false;
    }

    private static string Normalize(string value, bool stripDiacritics)
    {
        var (normalized, _) = NormalizeWithMap(value, stripDiacritics);
        return normalized;
    }

    private static (string Text, List<int> SourceIndices) NormalizeWithMap(string input, bool stripDiacritics)
    {
        var sb = new StringBuilder(input.Length);
        var map = new List<int>(input.Length);

        for (var i = 0; i < input.Length; i++)
        {
            var c = char.ToLowerInvariant(input[i]);
            if (!stripDiacritics)
            {
                sb.Append(c);
                map.Add(i);
                continue;
            }

            if (c is 'đ')
            {
                sb.Append('d');
                map.Add(i);
                continue;
            }

            foreach (var d in c.ToString().Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(d) != UnicodeCategory.NonSpacingMark)
                {
                    sb.Append(char.ToLowerInvariant(d));
                    map.Add(i);
                }
            }
        }

        return (sb.ToString(), map);
    }

    private static IEnumerable<string> SplitNameTokens(string name)
    {
        var start = 0;
        for (var i = 1; i < name.Length; i++)
        {
            var prev = name[i - 1];
            var cur = name[i];
            var boundary = !char.IsLetterOrDigit(cur)
                || !char.IsLetterOrDigit(prev)
                || (char.IsLower(prev) && char.IsUpper(cur))
                || (char.IsDigit(prev) != char.IsDigit(cur));
            if (boundary)
            {
                if (i > start)
                {
                    yield return name[start..i];
                }

                start = char.IsLetterOrDigit(cur) ? i : i + 1;
            }
        }

        if (start < name.Length)
        {
            yield return name[start..];
        }
    }

    private bool IsNameAllowedCore(string name, HnmoBannedWordsFilterConfiguration settings)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        var normName = Normalize(name, settings.IgnoreVietnameseDiacritics);
        var tokens = settings.CheckNameSubstrings
            ? SplitNameTokens(name).Select(x => Normalize(x, settings.IgnoreVietnameseDiacritics)).Where(x => x.Length > 0).ToList()
            : [normName];

        foreach (var word in settings.EnglishWords
            .Concat(settings.VietnameseWords)
            .Concat(settings.ReservedEnglishWords)
            .Concat(settings.ReservedVietnameseWords))
        {
            if (string.IsNullOrWhiteSpace(word))
            {
                continue;
            }

            var normWord = Normalize(word.Trim(), settings.IgnoreVietnameseDiacritics);
            if (normWord.Length == 0)
            {
                continue;
            }

            var wholeOrPrefix = IsWholeOrPrefix(settings, word);
            if (normName.StartsWith(normWord, StringComparison.Ordinal)
                || (!wholeOrPrefix && normName.Contains(normWord, StringComparison.Ordinal)))
            {
                return false;
            }

            if (settings.CheckNameSubstrings)
            {
                if (tokens.Any(t => t.StartsWith(normWord, StringComparison.Ordinal) || (!wholeOrPrefix && t.Contains(normWord, StringComparison.Ordinal))))
                {
                    return false;
                }

                if (normWord.Length >= MinimumNameSubstringLength && normName.Contains(normWord, StringComparison.Ordinal))
                {
                    return false;
                }
            }
        }

        return true;
    }
}
