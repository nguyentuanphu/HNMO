// <copyright file="MuunCommandResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Muun;

/// <summary>Result of executing a Muun command.</summary>
/// <param name="Ok"><c>true</c> if the command succeeded; otherwise <c>false</c>.</param>
/// <param name="Message">Localized status or refusal message.</param>
/// <param name="Json">Serialized <c>F5:2C</c> Muun state payload.</param>
public sealed record MuunCommandResult(bool Ok, string Message, string Json);
