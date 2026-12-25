// <copyright file="LoginNameState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.LoginNames;

/// <summary>Where a section of <c>hnmo-state.json</c> or a feature of <c>hnmo.player_feature_state</c> has login names.</summary>
/// <param name="Key">The name of the section or feature.</param>
/// <param name="Places">The places in its JSON.</param>
public sealed record LoginNameState(string Key, params LoginNamePlace[] Places)
{
    /// <summary>Gets how the key of a row has the login name, or <c>null</c> when it has none.</summary>
    public LoginNamePlace? RowKey { get; init; }

    /// <summary>Gets a value indicating whether the key of a row is the SHA-256 of the login name in capital letters.</summary>
    public bool HasHashedRowKey { get; init; }
}
