// <copyright file="OfflineAccount.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using HNMO.DataModel.Entities;

/// <summary>Summary model for offline player accounts (§1.1.1).</summary>
/// <param name="LoginName">The login name.</param>
/// <param name="EMail">The email address.</param>
/// <param name="State">The account state.</param>
/// <param name="RegistrationDate">The registration date.</param>
public sealed record OfflineAccount(string LoginName, string EMail, AccountState State, DateTime RegistrationDate);
