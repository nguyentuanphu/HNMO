// <copyright file="IPartyGroupedAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Represents an online account with optional party grouping metadata (§2.1.4).</summary>
public interface IPartyGroupedAccount
{
    /// <summary>Gets the login name.</summary>
    string LoginName { get; }

    /// <summary>Gets the active character name.</summary>
    string? CharacterName { get; }

    /// <summary>Gets the party master's character name.</summary>
    string? PartyMaster { get; }

    /// <summary>Gets the party member count.</summary>
    int PartySize { get; }
}
