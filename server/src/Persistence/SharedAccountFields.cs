// <copyright file="SharedAccountFields.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using HNMO.DataModel.Entities;

/// <summary>
/// The fields of an account which the shared database owns, without the coins: a login copies them into the season's own database.
/// </summary>
/// <param name="PasswordHash">The password hash.</param>
/// <param name="SecurityCode">The security code.</param>
/// <param name="EMail">The e-mail address.</param>
/// <param name="State">The state.</param>
/// <param name="LanguageIsoCode">The language.</param>
/// <param name="ChatBanUntil">The end of a chat ban.</param>
public sealed record SharedAccountFields(string PasswordHash, string SecurityCode, string EMail, AccountState State, string? LanguageIsoCode, DateTime? ChatBanUntil)
{
    /// <summary>Reads the fields of an account.</summary>
    /// <param name="account">The account.</param>
    /// <returns>The fields.</returns>
    public static SharedAccountFields Of(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return new SharedAccountFields(account.PasswordHash, account.SecurityCode, account.EMail, account.State, account.LanguageIsoCode, account.ChatBanUntil);
    }

    /// <inheritdoc />
    public override string ToString() => nameof(SharedAccountFields); // never the password hash in a log

    /// <summary>Writes the fields which are different into an account.</summary>
    /// <param name="account">The account.</param>
    internal void WriteTo(Account account) => this.WriteChanges(Of(account) with { LanguageIsoCode = this.LanguageIsoCode is null ? null : account.LanguageIsoCode }, account);

    /// <summary>Writes only the fields which were changed, so that what others changed meanwhile stays.</summary>
    /// <param name="before">The fields before the change.</param>
    /// <param name="account">The account.</param>
    internal void WriteChanges(SharedAccountFields before, Account account)
    {
        if (this.PasswordHash != before.PasswordHash)
        {
            account.PasswordHash = this.PasswordHash;
        }

        if (this.SecurityCode != before.SecurityCode)
        {
            account.SecurityCode = this.SecurityCode;
        }

        if (this.EMail != before.EMail)
        {
            account.EMail = this.EMail;
        }

        if (this.State != before.State)
        {
            account.State = this.State;
        }

        if (this.LanguageIsoCode != before.LanguageIsoCode)
        {
            account.LanguageIsoCode = this.LanguageIsoCode!;
        }

        if (this.ChatBanUntil != before.ChatBanUntil)
        {
            account.ChatBanUntil = this.ChatBanUntil;
        }
    }
}
