// <copyright file="DisconnectAccountOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Outcome of disconnecting a logged-in account.</summary>
public enum DisconnectAccountOutcome
{
    /// <summary>Account was disconnected.</summary>
    Disconnected,

    /// <summary>Account was disconnected and blocked.</summary>
    DisconnectedAndBlocked,

    /// <summary>Account was already offline.</summary>
    AlreadyOffline,

    /// <summary>Partial disconnect across servers.</summary>
    PartlyDone,
}
