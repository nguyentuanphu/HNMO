// <copyright file="ChatCommandViewItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Models;

/// <summary>View model for chat command configuration entries (§1.1.1).</summary>
/// <param name="Command">The command trigger.</param>
/// <param name="Description">The localized description.</param>
/// <param name="MinimumCharacterStatus">The minimum required character status.</param>
/// <param name="IsActive">Whether the command is active.</param>
public sealed record ChatCommandViewItem(string Command, string Description, string MinimumCharacterStatus, bool IsActive);
