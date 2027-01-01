// <copyright file="SetupChecklistDocument.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Shared computer-wide setup wizard checklist stored beside host settings.</summary>
public sealed class SetupChecklistDocument
{
    /// <summary>Gets or sets a value indicating whether the wizard has been completed at least once.</summary>
    public bool CompletedOnce { get; set; }

    /// <summary>Gets or sets a value indicating whether the wizard was dismissed for later resume.</summary>
    public bool Dismissed { get; set; }

    /// <summary>Gets or sets the step remembered for resuming.</summary>
    public SetupWizardStep CurrentStep { get; set; } = SetupWizardStep.SeasonsAndHub;

    /// <summary>Gets or sets a value indicating whether one-time takeover of old per-season progress already ran.</summary>
    public bool LegacyTakeoverDone { get; set; }

    /// <summary>Gets or sets the step names marked completed.</summary>
    public HashSet<string> CompletedSteps { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets the step names explicitly unchecked by the host (never overridden by auto-credit).</summary>
    public HashSet<string> ExplicitlyUncheckedSteps { get; set; } = new(StringComparer.Ordinal);

    /// <summary>Gets or sets pending difficulty presets queued per season for first load in 3-step mode.</summary>
    public Dictionary<string, string> PendingPresets { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets recorded skip reasons when a pending preset was skipped instead of overwriting rates.</summary>
    public Dictionary<string, string> PresetSkipReasons { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets the saved custom server name.</summary>
    public string? CustomServerName { get; set; }

    /// <summary>Gets or sets the optional plain-text server description.</summary>
    public string? ServerDescription { get; set; }

    /// <summary>Gets or sets the configured public address.</summary>
    public string? PublicAddress { get; set; }

    /// <summary>Gets or sets the configured web port (1-65535).</summary>
    public int? WebPort { get; set; }

    /// <summary>Gets or sets the configured game address (empty, <c>public</c>, domain name, or IPv4).</summary>
    public string? GameAddress { get; set; }

    /// <summary>Gets or sets a value indicating whether outbound email is enabled (starts off).</summary>
    public bool OutboundEmailEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the outbound email section is expanded (starts collapsed).</summary>
    public bool OutboundEmailExpanded { get; set; }

    /// <summary>Gets or sets the host's own public Google web client ID (null when skipped; never falls back to Hub).</summary>
    public string? GoogleClientId { get; set; }
}
