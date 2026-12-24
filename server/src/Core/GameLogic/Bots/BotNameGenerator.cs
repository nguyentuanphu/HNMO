// <copyright file="BotNameGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Makes names for bots which look like those of players, and which aren't similar to each other.</summary>
/// <param name="random">The randomizer.</param>
/// <param name="isReserved">Knows which names nobody can have.</param>
/// <remarks>Unconfirmed: the pieces of the names are own ones.</remarks>
public sealed class BotNameGenerator(IRandomizer random, Func<string, bool>? isReserved = null)
{
    private const int MinimumLength = 4;
    private const int MaximumLength = 10;
    private const int UsualTries = 50;
    private const int CrowdedTries = 5000;
    private const int ShortestRoot = 3;
    private const int FrameMinimumLength = 7;
    private const int TwoLettersMinimumLength = 6;

    private readonly HashSet<string> _features = [];

    /// <summary>Gets what is left of a name without its decoration.</summary>
    /// <param name="name">The name in lower case.</param>
    /// <returns>At least three letters, if the name has as many.</returns>
    /// <remarks>Unconfirmed: only one decoration at the beginning is taken away, but every one at the end.</remarks>
    public static string GetRoot(string name)
    {
        var result = name.AsSpan();
        foreach (var decoration in (string[])["the", "x", "i"])
        {
            if (result.StartsWith(decoration, StringComparison.Ordinal) && result.Length - decoration.Length >= ShortestRoot)
            {
                result = result[decoration.Length..];
                break;
            }
        }

        while (result.Length > ShortestRoot && "xzaeiou".Contains(result[^1], StringComparison.Ordinal))
        {
            result = result[..^1];
        }

        return result.ToString();
    }

    /// <summary>Notes a name which exists already.</summary>
    /// <param name="name">The name.</param>
    public void Add(string name) => this._features.UnionWith(GetFeatures(name));

    /// <summary>Determines whether a name is the same as another one, or nearly.</summary>
    /// <param name="name">The name.</param>
    /// <returns><c>true</c>, if it is.</returns>
    public bool IsTooSimilar(string name) => GetFeatures(name).Any(this._features.Contains);

    /// <summary>Makes a new name and notes it.</summary>
    /// <returns>The name; <c>null</c> if no free one was found.</returns>
    public string? Next()
    {
        for (var i = 0; i < UsualTries + CrowdedTries; i++)
        {
            var name = i < UsualTries ? this.Draw() : this.DrawCrowded();
            if (name.Length is >= MinimumLength and <= MaximumLength && isReserved?.Invoke(name) is not true && !this.IsTooSimilar(name))
            {
                this.Add(name);
                return name;
            }
        }

        return null;
    }

    private static HashSet<string> GetFeatures(string name)
    {
        var lower = name.ToLowerInvariant();
        var result = new HashSet<string> { "=" + lower, "root " + GetRoot(lower) };
        if (lower.Length >= FrameMinimumLength)
        {
            result.Add($"frame {lower[..3]}-{lower[^3..]}");
        }

        result.UnionWith(GetWords(name).Select(x => "word " + x));
        if (lower.Length >= MinimumLength)
        {
            var once = Shorten(lower).ToList();
            result.UnionWith(once.Append(lower).Select(x => "~" + x));
            if (lower.Length >= TwoLettersMinimumLength)
            {
                result.UnionWith(once.SelectMany(Shorten).Select(x => "~" + x));
            }
        }

        return result;
    }

    private static IEnumerable<string> Shorten(string name) => Enumerable.Range(0, name.Length).Select(x => name.Remove(x, 1));

    /// <summary>Gets the words of a name with more than one, such as DeadFang. Decorations aren't words.</summary>
    private static IEnumerable<string> GetWords(string name)
    {
        var starts = Enumerable.Range(1, Math.Max(0, name.Length - 1)).Where(x => char.IsUpper(name[x]) && !char.IsUpper(name[x - 1])).Prepend(0).ToList();
        return starts.Count < 2
            ? []
            : starts.Zip(starts.Skip(1).Append(name.Length), (from, to) => name[from..to].ToLowerInvariant()).Where(x => x.Length >= ShortestRoot && x != "the");
    }

    private string Draw()
    {
        switch (random.NextInt(0, 100))
        {
            case < 50:
                return this.Pick(BotNameParts.Starts) + this.Pick(BotNameParts.Middles) + this.Pick(BotNameParts.Ends);
            case < 85:
                var (first, second) = (this.Pick(BotNameParts.Prefixes), this.Pick(BotNameParts.Suffixes));
                return first == second ? string.Empty : first + second;
            default:
                var word = this.Pick(BotNameParts.Words);
                return random.NextInt(0, 4) switch
                {
                    0 => $"x{word}x",
                    1 => "The" + word,
                    2 => word + "z",
                    _ => word,
                };
        }
    }

    private string DrawCrowded()
        => this.Pick(BotNameParts.Starts) + this.Pick(BotNameParts.CrowdedMiddles) + this.Pick(BotNameParts.Ends) + this.Pick(BotNameParts.CrowdedTails);

    private string Pick(IReadOnlyList<string> parts) => parts[random.NextInt(0, parts.Count)];
}
