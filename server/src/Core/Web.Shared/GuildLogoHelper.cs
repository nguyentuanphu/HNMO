// <copyright file="GuildLogoHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

/// <summary>Decodes 8x8 4-bpp guild logos to palette hex colors (§3.4).</summary>
public static class GuildLogoHelper
{
    private static readonly string?[] Palette =
    [
        null,
        "#000000",
        "#8c8a8d",
        "#ffffff",
        "#fe0000",
        "#ff8a00",
        "#ffff00",
        "#8cff01",
        "#00ff00",
        "#01ff8d",
        "#00ffff",
        "#008aff",
        "#0000fe",
        "#8c00ff",
        "#ff00fe",
        "#ff008c",
    ];

    /// <summary>Gets the hex color at <c>(x, y)</c> in an 8x8 4-bpp <paramref name="logo"/>, or <c>null</c> if transparent/invalid.</summary>
    /// <param name="logo">The 32-byte logo bitmap.</param>
    /// <param name="x">X coordinate (0..7).</param>
    /// <param name="y">Y coordinate (0..7).</param>
    /// <returns>The hex color string, or <c>null</c>.</returns>
    public static string? GetPixelColor(byte[]? logo, int x, int y)
    {
        if (logo is not { Length: >= 32 } || x is < 0 or >= 8 || y is < 0 or >= 8)
        {
            return null;
        }

        var byteIndex = (y * 4) + (x / 2);
        var nibble = (x & 1) == 0
            ? (logo[byteIndex] >> 4) & 0x0F
            : logo[byteIndex] & 0x0F;
        return Palette[nibble];
    }
}
