// <copyright file="TextExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Text;

/// <summary>Makes texts fit into the packets.</summary>
internal static class TextExtensions
{
    /// <summary>Cuts a text to the length of a field.</summary>
    /// <param name="text">The text.</param>
    /// <param name="maximumBytes">The bytes of the field.</param>
    /// <returns>As many whole characters as the field can hold. Unconfirmed: that it's cut. Otherwise the whole packet couldn't be sent.</returns>
    public static string Fit(this string? text, int maximumBytes)
        => string.IsNullOrEmpty(text) ? string.Empty : text[..Encoding.UTF8.GetCharacterCountOfMaxByteCount(text, maximumBytes)];
}
