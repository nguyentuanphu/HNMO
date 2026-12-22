// <copyright file="Guild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>A guild.</summary>
public class Guild
{
    /// <summary>Gets or sets the name.</summary>
    public string? Name { get; set; }

    /// <summary>Gets or sets the logo of 8 x 8 pixels with 16 colors, which has 32 bytes.</summary>
    public byte[]? Logo { get; set; }

    /// <summary>Gets or sets the score.</summary>
    public int Score { get; set; }

    /// <summary>Gets or sets the notice for the members.</summary>
    public string? Notice { get; set; }

    /// <summary>Gets or sets the rival.</summary>
    public virtual Guild? Hostility { get; set; }

    /// <summary>Gets or sets the leading guild of the alliance.</summary>
    public virtual Guild? AllianceGuild { get; set; }
}
