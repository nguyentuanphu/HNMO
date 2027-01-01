// <copyright file="EscrowCreateError.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

/// <summary>Validation errors returned when creating an escrow contract.</summary>
public enum EscrowCreateError
{
    /// <summary>No error; contract was created.</summary>
    None = 0,

    /// <summary>Escrow feature is disabled by host configuration.</summary>
    FeatureDisabled = 1,

    /// <summary>Caller is not signed in to a player account.</summary>
    NotSignedIn = 2,

    /// <summary>Required second password / PIN is missing or invalid.</summary>
    SecondPasswordInvalid = 3,

    /// <summary>Account does not meet the minimum age requirement.</summary>
    AccountTooNew = 4,

    /// <summary>Request is null or contains malformed/negative values.</summary>
    InvalidRequest = 5,

    /// <summary>No items, no Zen, and no jewel stacks were offered.</summary>
    EmptyGoods = 6,

    /// <summary>Requested price is non-positive or uses a disallowed currency.</summary>
    InvalidPrice = 7,

    /// <summary>At least one offered item is banned from escrow.</summary>
    BannedItem = 8,

    /// <summary>Contract meets or exceeds high-value thresholds and lacks explicit confirmation.</summary>
    HighValueConfirmationRequired = 9,

    /// <summary>Target buyer matches the seller's own account login or character name.</summary>
    SelfTargetBuyer = 10,

    /// <summary>Seller already has the maximum number of simultaneous open contracts.</summary>
    TooManyOpenContracts = 11,

    /// <summary>At least one offered item is still within its post-escrow trade cooldown.</summary>
    ItemOnCooldown = 12,
}
