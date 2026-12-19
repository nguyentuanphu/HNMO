// <copyright file="PrimaryCtaAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Core;

/// <summary>
/// Resolved primary call-to-action button mode in the Mockup V2 launcher.
/// </summary>
public enum PrimaryCtaAction
{
    /// <summary>Launch game immediately.</summary>
    Play,

    /// <summary>Download/apply mandatory update or repair, then launch.</summary>
    UpdateAndPlay,

    /// <summary>An update or verification operation is currently running.</summary>
    Updating,

    /// <summary>Re-check server reachability when selected server is offline.</summary>
    CheckConnection,

    /// <summary>Repair/reinstall missing or corrupt local client assets.</summary>
    DownloadClient,
}
