// <copyright file="CapturedConnectionExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.Analyzer;

using System.Globalization;

/// <summary>Extensions for captured connections.</summary>
public static class CapturedConnectionExtensions
{
    /// <summary>Reads bytes which are written as text.</summary>
    /// <param name="hexString">The text, such as <c>C1 04 00 01</c>.</param>
    /// <returns>The bytes; <c>null</c> if the text has none, or has a mistake.</returns>
    public static byte[]? TryParseArray(this string hexString)
    {
        var parts = hexString.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var result = new byte[parts.Length];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!byte.TryParse(parts[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out result[i]))
            {
                return null;
            }
        }

        return result.Length == 0 ? null : result;
    }
}
