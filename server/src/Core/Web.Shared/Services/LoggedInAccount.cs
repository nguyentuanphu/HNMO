// <copyright file="LoggedInAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Represents a currently logged-in account row (§1.1.1, §2.1.4).</summary>
/// <param name="LoginName">The login name.</param>
/// <param name="CharacterName">The active character name.</param>
/// <param name="PartyMaster">The party master's character name.</param>
/// <param name="PartySize">The party member count.</param>
/// <param name="ServerId">The game server ID.</param>
public sealed record LoggedInAccount(
    string LoginName,
    string? CharacterName,
    string? PartyMaster,
    int PartySize,
    int ServerId) : IPartyGroupedAccount;
