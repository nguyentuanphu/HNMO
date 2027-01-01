// <copyright file="PublicItemTrailItemSummary.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.ActivityLog;

/// <summary>Sanitized schema v1 item summary returned by the public item trail (never includes item serials).</summary>
public sealed record PublicItemTrailItemSummary
{
    /// <summary>Gets the item group.</summary>
    public byte Group { get; init; }

    /// <summary>Gets the item number within its group.</summary>
    public short Number { get; init; }

    /// <summary>Gets the English item name.</summary>
    public string NameEn { get; init; } = string.Empty;

    /// <summary>Gets the Vietnamese item name when available.</summary>
    public string NameVi { get; init; } = string.Empty;

    /// <summary>Gets the upgrade level (<c>0..15</c>).</summary>
    public byte Level { get; init; }

    /// <summary>Gets a value indicating whether the item has a skill.</summary>
    public bool HasSkill { get; init; }

    /// <summary>Gets a value indicating whether the item has luck.</summary>
    public bool HasLuck { get; init; }

    /// <summary>Gets the extra option level.</summary>
    public byte OptionLevel { get; init; }

    /// <summary>Gets the excellent option names.</summary>
    public IReadOnlyList<string> ExcellentOptions { get; init; } = [];

    /// <summary>Gets the optional ancient set name.</summary>
    public string? AncientSetName { get; init; }

    /// <summary>Gets the optional Jewel of Harmony option name.</summary>
    public string? HarmonyOption { get; init; }

    /// <summary>Gets a value indicating whether the item has a Jewel of Guardian option.</summary>
    public bool HasGuardianOption { get; init; }

    /// <summary>Gets the socket option names.</summary>
    public IReadOnlyList<string> SocketOptions { get; init; } = [];

    /// <summary>Gets the qualified class requirement codes.</summary>
    public IReadOnlyList<string> ClassCodes { get; init; } = [];

    /// <summary>Builds a sanitized public item summary from an <see cref="ActivityItemSnapshot"/> (dropping the serial).</summary>
    /// <param name="snapshot">The internal snapshot.</param>
    /// <returns>The sanitized summary.</returns>
    public static PublicItemTrailItemSummary FromSnapshot(ActivityItemSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var nameEn = !string.IsNullOrWhiteSpace(snapshot.NameEn) ? snapshot.NameEn : snapshot.Description;
        return new PublicItemTrailItemSummary
        {
            Group = snapshot.Group,
            Number = snapshot.Number,
            NameEn = nameEn,
            NameVi = snapshot.NameVi ?? string.Empty,
            Level = (byte)Math.Clamp(snapshot.Level, (byte)0, (byte)15),
            HasSkill = snapshot.HasSkill,
            HasLuck = snapshot.HasLuck,
            OptionLevel = snapshot.OptionLevel,
            ExcellentOptions = snapshot.ExcellentOptions ?? [],
            AncientSetName = snapshot.AncientSetName,
            HarmonyOption = snapshot.HarmonyOption,
            HasGuardianOption = snapshot.HasGuardianOption,
            SocketOptions = snapshot.SocketOptions ?? [],
            ClassCodes = snapshot.ClassCodes ?? [],
        };
    }
}
