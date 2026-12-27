// <copyright file="AccountStateChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.ComponentModel.DataAnnotations;
using HNMO.DataModel.Entities;

/// <summary>DTO for changing an account state (§3).</summary>
public sealed class AccountStateChange
{
    /// <summary>Gets or sets the target account state.</summary>
    [Required]
    public AccountState State { get; set; }
}
