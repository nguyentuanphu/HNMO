// <copyright file="Account.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using System.ComponentModel;
using HNMO.AttributeSystem;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>
/// An account.
/// </summary>
[AggregateRoot]
public class Account
{
    /// <summary>Gets or sets the login name.</summary>
    [Required]
    public string LoginName { get; set; } = string.Empty;

    /// <summary>Gets or sets the hash of the password.</summary>
    [Secret]
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Gets or sets the security code.</summary>
    [Secret]
    public string SecurityCode { get; set; } = string.Empty;

    /// <summary>Gets or sets the e-mail address.</summary>
    public string EMail { get; set; } = string.Empty;

    /// <summary>Gets or sets the ISO code of the language.</summary>
    [DefaultValue("en")]
    public string LanguageIsoCode { get; set; } = "en";

    /// <summary>Gets or sets the end of the chat ban.</summary>
    public DateTime? ChatBanUntil { get; set; }

    /// <summary>Gets the unlocked character classes.</summary>
    [HiddenAtCreation]
    public virtual ICollection<CharacterClass> UnlockedCharacterClasses { get; protected set; } = null!;

    /// <summary>Gets or sets the date of the registration.</summary>
    public DateTime RegistrationDate { get; set; } = DateTime.UtcNow;

    /// <summary>Gets or sets the state.</summary>
    public AccountState State { get; set; }

    /// <summary>Gets or sets the time zone.</summary>
    public short TimeZone { get; set; }

    /// <summary>Gets or sets the password of the vault.</summary>
    [HiddenAtCreation]
    [Secret]
    public string VaultPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets the vault.</summary>
    [MemberOfAggregate]
    [HiddenAtCreation]
    public virtual ItemStorage? Vault { get; set; }

    /// <summary>Gets or sets a value indicating whether the vault is extended.</summary>
    public bool IsVaultExtended { get; set; }

    /// <summary>Gets or sets the number of WCoinC.</summary>
    [Browsable(false)]
    public int WCoinC { get; set; }

    /// <summary>Gets or sets the number of WCoinP.</summary>
    [Browsable(false)]
    public int WCoinP { get; set; }

    /// <summary>Gets or sets the number of goblin points.</summary>
    [Browsable(false)]
    public int GoblinPoints { get; set; }

    /// <summary>Gets or sets a value indicating whether the account is a template.</summary>
    [Browsable(false)]
    [HiddenAtCreation]
    public bool IsTemplate { get; set; }

    /// <summary>Gets or sets a value indicating whether the account is a bot.</summary>
    public bool IsBot { get; set; }

    /// <summary>Gets or sets a value indicating whether the network observation is active.</summary>
    public bool IsNetworkObservationActive { get; set; }

    /// <summary>Gets the characters.</summary>
    [MemberOfAggregate]
    [HiddenAtCreation]
    public virtual ICollection<Character> Characters { get; protected set; } = null!;

    /// <summary>Gets the attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<StatAttribute> Attributes { get; protected set; } = null!;

    /// <summary>Gets the granted attributes.</summary>
    [MemberOfAggregate]
    public virtual ICollection<AccountAttributeGrant> AttributeGrants { get; protected set; } = null!;

    /// <inheritdoc />
    public override string ToString() => this.LoginName;
}
