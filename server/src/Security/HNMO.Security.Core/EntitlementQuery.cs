// <copyright file="EntitlementQuery.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>What the entitlement rules need to know. The caller collects it; the rules read nothing else.</summary>
public sealed record EntitlementQuery
{
    /// <summary>Gets the content of the licence file; <c>null</c> when there is none.</summary>
    public byte[]? Licence { get; init; }

    /// <summary>Gets this computer's id.</summary>
    public string MachineId { get; init; } = string.Empty;

    /// <summary>Gets the id earlier versions used for this computer.</summary>
    public string? LegacyMachineId { get; init; }

    /// <summary>Gets a value indicating whether the hub retired the binding to the earlier id.</summary>
    public bool IsLegacyRetired { get; init; }

    /// <summary>Gets the season of this program (<c>s6</c>, <c>s9</c>, <c>arena</c> or <c>classic</c>).</summary>
    public string Season { get; init; } = "s6";

    /// <summary>Gets the day the licence's end is compared with.</summary>
    public DateOnly Today { get; init; }

    /// <summary>Gets a value indicating whether a licence bound to another computer id stays in use (the system was reinstalled).</summary>
    public bool KeepsPlanOnNewComputer { get; init; }

    /// <summary>Gets a value indicating whether the hub withdrew the licence in its last answer.</summary>
    public bool IsWithdrawn { get; init; }

    /// <summary>Gets a value indicating whether the licence couldn't be confirmed for longer than allowed.</summary>
    public bool IsConfirmationOverdue { get; init; }

    /// <summary>Gets the hub's signed list of withdrawn licences; <c>null</c> when there is none.</summary>
    public byte[]? WithdrawalList { get; init; }

    /// <summary>Gets the result of the check of the program files.</summary>
    public SecurityIntegrityStatus Package { get; init; } = SecurityIntegrityStatus.Ok;
}
