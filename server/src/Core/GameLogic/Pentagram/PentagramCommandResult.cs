// <copyright file="PentagramCommandResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Pentagram;

/// <summary>Result of handling a Pentagram command.</summary>
/// <param name="Ok">Whether the command succeeded.</param>
/// <param name="Code">A machine-readable result code.</param>
/// <param name="Message">A short human-readable status message.</param>
/// <param name="PayloadJson">The serialized <c>F5:5C</c> snapshot payload.</param>
public sealed record PentagramCommandResult(bool Ok, string Code, string Message, string PayloadJson);
