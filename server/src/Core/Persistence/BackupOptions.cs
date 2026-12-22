// <copyright file="BackupOptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>Says what belongs to a backup.</summary>
public class BackupOptions
{
    /// <summary>Gets or sets a value indicating whether the accounts and what the characters have in the gens are included.</summary>
    /// <remarks>Unconfirmed: that they are included by default.</remarks>
    public bool IncludeAccounts { get; set; } = true;
}
