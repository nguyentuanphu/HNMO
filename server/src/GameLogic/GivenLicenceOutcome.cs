// <copyright file="GivenLicenceOutcome.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>What came of asking the hub for the licence given to this server.</summary>
public enum GivenLicenceOutcome
{
    /// <summary>The hub has nothing new for this server.</summary>
    NothingNew,

    /// <summary>A new or changed licence came.</summary>
    Given,

    /// <summary>The account's sign-in ended or isn't linked to this computer any more: the host has to sign in again.</summary>
    SignInEnded,

    /// <summary>The hub couldn't be reached or couldn't answer now.</summary>
    NotAnswered,
}
