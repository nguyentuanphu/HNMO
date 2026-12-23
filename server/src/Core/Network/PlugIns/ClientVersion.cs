// <copyright file="ClientVersion.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.PlugIns;

/// <summary>
/// Identifies a client protocol generation by season, episode, and language.
/// </summary>
/// <param name="Season">Major season number.</param>
/// <param name="Episode">Minor episode number.</param>
/// <param name="Language">Client localization language.</param>
public readonly record struct ClientVersion(byte Season, byte Episode, ClientLanguage Language)
    : IComparable<ClientVersion>, IComparable
{
    /// <summary>Gets the packed numeric version <c>(Season &lt;&lt; 8) + Episode</c>.</summary>
    public int CombinedVersion => (this.Season << 8) + this.Episode;

    /// <summary>Returns <see langword="true"/> when <paramref name="left"/> compares greater than <paramref name="right"/>.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>Comparison result.</returns>
    public static bool operator >(ClientVersion left, ClientVersion right) => left.CompareTo(right) > 0;

    /// <summary>Returns <see langword="true"/> when <paramref name="left"/> compares less than <paramref name="right"/>.</summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>Comparison result.</returns>
    public static bool operator <(ClientVersion left, ClientVersion right) => left.CompareTo(right) < 0;

    /// <summary>
    /// Evaluates <c>left.CompareTo(right) &gt; 0</c>. Strict comparison retained for v1 parity (spec Q1).
    /// </summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>Strict greater-than result matching legacy parity.</returns>
    public static bool operator >=(ClientVersion left, ClientVersion right) => left.CompareTo(right) > 0;

    /// <summary>
    /// Evaluates <c>left.CompareTo(right) &lt; 0</c>. Strict comparison retained for v1 parity (spec Q1).
    /// </summary>
    /// <param name="left">Left operand.</param>
    /// <param name="right">Right operand.</param>
    /// <returns>Strict less-than result matching legacy parity.</returns>
    public static bool operator <=(ClientVersion left, ClientVersion right) => left.CompareTo(right) < 0;

    /// <inheritdoc />
    public int CompareTo(ClientVersion other)
    {
        if (other.Language != ClientLanguage.Invariant && this.Language != other.Language)
        {
            return int.MinValue;
        }

        var delta = (this.CombinedVersion - other.CombinedVersion) * 10;
        var specificityBonus = this.Language != ClientLanguage.Invariant && other.Language == ClientLanguage.Invariant ? 1 : 0;
        return delta + specificityBonus;
    }

    /// <inheritdoc />
    public int CompareTo(object? obj)
    {
        if (obj is null)
        {
            return 1;
        }

        if (obj is ClientVersion other)
        {
            return this.CompareTo(other);
        }

        throw new ArgumentException($"Object must be of type {nameof(ClientVersion)}.", nameof(obj));
    }

    /// <inheritdoc />
    public override string ToString() => $"{this.Season}.{this.Episode} ({this.Language})";
}
