// <copyright file="AdminUser.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

/// <summary>A user of the administration.</summary>
/// <remarks>Unconfirmed: which class has which of the names in the contract, their types, defaults and meaning. <see cref="Role"/> isn't among the names there.</remarks>
public class AdminUser : IIdentifiable
{
    /// <inheritdoc />
    public Guid Id { get; set; }

    /// <summary>Gets or sets the name for the login.</summary>
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the name in the form in which it's searched.</summary>
    public string NormalizedLoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the hash of the password.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the names of the roles, separated by commas.</summary>
    public string Role { get; set; } = nameof(AdminRole.Viewer);

    /// <summary>Gets or sets a value indicating whether the user can't log in.</summary>
    public bool IsDisabled { get; set; }

    /// <summary>Gets or sets a value which changes when older sessions must end.</summary>
    public string SecurityStamp { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether a second factor is needed for the login.</summary>
    public bool IsTwoFactorEnabled { get; set; }

    /// <summary>Gets or sets the encrypted key of the second factor.</summary>
    public string? ProtectedAuthenticatorKey { get; set; }

    /// <summary>Gets or sets the last time step whose code was used, so that no code works twice.</summary>
    public long? LastAcceptedTotpStep { get; set; }

    /// <summary>Gets or sets the hashes of the recovery codes which weren't used yet, separated by semicolons.</summary>
    public string? RecoveryCodeHashes { get; set; }

    /// <summary>Gets or sets the time until which the user is locked out.</summary>
    public DateTimeOffset? LockoutEnd { get; set; }

    /// <summary>Gets or sets the time at which the user was created.</summary>
    public DateTime CreatedAtUtc { get; set; }

    /// <summary>Gets or sets the time of the last login.</summary>
    public DateTime? LastLoginAtUtc { get; set; }
}
