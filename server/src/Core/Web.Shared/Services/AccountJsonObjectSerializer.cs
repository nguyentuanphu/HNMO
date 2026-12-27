// <copyright file="AccountJsonObjectSerializer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Text.Json;
using HNMO.DataModel.Entities;

/// <summary>Serializes <see cref="Account"/> to JSON while temporarily stripping credentials without mutating live state (§2.1.4).</summary>
public static class AccountJsonObjectSerializer
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
    };

    /// <summary>Serializes <paramref name="account"/> with <c>PasswordHash</c>, <c>SecurityCode</c>, and <c>VaultPassword</c> blanked during serialization.</summary>
    /// <param name="account">The account entity.</param>
    /// <returns>The UTF-8 JSON string.</returns>
    public static string Serialize(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        var originalPasswordHash = account.PasswordHash;
        var originalSecurityCode = account.SecurityCode;
        var originalVaultPassword = account.VaultPassword;
        try
        {
            account.PasswordHash = string.Empty;
            account.SecurityCode = string.Empty;
            account.VaultPassword = string.Empty;
            var dto = new
            {
                account.LoginName,
                account.EMail,
                account.PasswordHash,
                account.SecurityCode,
                account.VaultPassword,
                account.State,
                account.RegistrationDate,
                account.IsVaultExtended,
            };
            return JsonSerializer.Serialize(dto, Options);
        }
        finally
        {
            account.PasswordHash = originalPasswordHash;
            account.SecurityCode = originalSecurityCode;
            account.VaultPassword = originalVaultPassword;
        }
    }
}
