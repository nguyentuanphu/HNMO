// <copyright file="EncodingExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Text;

/// <summary>Extensions for encodings.</summary>
public static class EncodingExtensions
{
    /// <summary>Counts how many characters at the start of a text fit into a number of bytes.</summary>
    /// <param name="encoding">The encoding.</param>
    /// <param name="text">The text.</param>
    /// <param name="maximum">The number of bytes.</param>
    /// <returns>The number of characters. It never ends within a character which needs two of them.</returns>
    public static int GetCharacterCountOfMaxByteCount(this Encoding encoding, string text, int maximum)
    {
        if (string.IsNullOrEmpty(text) || maximum <= 0)
        {
            return 0;
        }

        var (characters, bytes) = (0, 0);
        while (characters < text.Length)
        {
            var length = char.IsSurrogatePair(text, characters) ? 2 : 1;
            bytes += encoding.GetByteCount(text.AsSpan(characters, length));
            if (bytes > maximum)
            {
                break;
            }

            characters += length;
        }

        return characters;
    }
}
