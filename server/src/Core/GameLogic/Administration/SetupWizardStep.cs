// <copyright file="SetupWizardStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Named steps of the host setup wizard.</summary>
public enum SetupWizardStep
{
    /// <summary>Step 1: active seasons and optional Hub account link.</summary>
    SeasonsAndHub = 0,

    /// <summary>Step 2: server name, description, and difficulty preset.</summary>
    ServerNameAndPresets = 1,

    /// <summary>Step 3 (full mode): public/game address, web port, and optional outbound email.</summary>
    AddressAndEmail = 2,

    /// <summary>Step 4 (full mode): optional player Google sign-in using the host's own web client ID.</summary>
    GoogleSignIn = 3,

    /// <summary>Final step: newest backup status, administrator 2FA status, and completion.</summary>
    SafetyAndFinish = 4,
}
