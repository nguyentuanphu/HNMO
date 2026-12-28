// <copyright file="BotAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Summary model for bot player accounts (§1.1.1).</summary>
/// <param name="LoginName">The login name.</param>
/// <param name="CharacterName">The active character name.</param>
/// <param name="MapName">The current map name.</param>
public sealed record BotAccount(string LoginName, string CharacterName, string MapName);
