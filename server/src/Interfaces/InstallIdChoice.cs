// <copyright file="InstallIdChoice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>
/// The host's choice when a backup from another HNMO folder is restored: which install id (the server's identity, which
/// the folder's code for the developer hub and the licence's folder limit are made from) this folder keeps.
/// </summary>
public enum InstallIdChoice
{
    /// <summary>No choice given: fine for a backup of this folder, refused for one from another folder.</summary>
    NotGiven,

    /// <summary>Take the backup's install id: the server moved here (the old folder should not run any more).</summary>
    TakeBackup,

    /// <summary>Keep this folder's own install id: only the data comes over, the old folder stays its own server.</summary>
    KeepThisFolder,
}
