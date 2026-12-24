// <copyright file="BlockNotice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>What a player is told about a block.</summary>
/// <param name="Json">The content for the client, in both languages.</param>
/// <param name="Text">The same as a text in English.</param>
/// <param name="VietnameseText">The same as a text in Vietnamese.</param>
public sealed record BlockNotice(string Json, string Text, string VietnameseText);
