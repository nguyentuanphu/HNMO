// <copyright file="SharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Knows where the shared accounts are.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public static class SharedAccountStore
{
    /// <summary>Gets or sets the store. It's empty in Season 6, which owns the accounts, and set at the start of the other realms.</summary>
    public static ISharedAccountStore? Current { get; set; }
}
