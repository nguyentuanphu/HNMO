// <copyright file="SetupWizardMode.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Flow mode for the initial host setup wizard.</summary>
public enum SetupWizardMode
{
    /// <summary>Default first-run quick 3-step wizard (Seasons &amp; Hub, Server name &amp; preset, Safety &amp; finish).</summary>
    Quick3Step = 0,

    /// <summary>Full 5-step wizard including address/email and optional player Google sign-in.</summary>
    Full5Step = 1,
}
