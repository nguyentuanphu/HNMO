// <copyright file="LetterLimits.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>The limits of the letters of a character.</summary>
public static class LetterLimits
{
    /// <summary>Determines whether a letter exists. Requests for others are ignored.</summary>
    /// <param name="count">The number of letters.</param>
    /// <param name="index">The index from the client, or of the letter which was searched.</param>
    /// <returns><c>true</c>, if the letter exists.</returns>
    public static bool Exists(int count, int index) => index >= 0 && index < count;
}
