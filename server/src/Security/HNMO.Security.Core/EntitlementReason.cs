// <copyright file="EntitlementReason.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>Why a server has the limits it has. The numbers are part of the native interface: never change one, only add.</summary>
public enum EntitlementReason
{
    /// <summary>The licence is valid and its limits are in force.</summary>
    Licensed = 0,

    /// <summary>There is no licence file: the free server.</summary>
    NoLicence = 1,

    /// <summary>The licence file can't be read.</summary>
    LicenceUnreadable = 2,

    /// <summary>The licence isn't signed by HNMO.</summary>
    LicenceNotGenuine = 3,

    /// <summary>The licence has ended.</summary>
    LicenceExpired = 4,

    /// <summary>The licence belongs to another computer.</summary>
    OtherComputer = 5,

    /// <summary>The licence doesn't include this season.</summary>
    OtherSeason = 6,

    /// <summary>HNMO withdrew the licence.</summary>
    Withdrawn = 7,

    /// <summary>The licence couldn't be confirmed for too long.</summary>
    NotConfirmed = 8,

    /// <summary>A program file of this folder was changed or is missing.</summary>
    PackageChanged = 9,

    /// <summary>The security library this release came with is missing or can't be loaded.</summary>
    LibraryMissing = 10,
}
