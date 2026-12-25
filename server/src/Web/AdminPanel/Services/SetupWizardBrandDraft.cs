// <copyright file="SetupWizardBrandDraft.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Text.Json.Serialization;
using HNMO.Interfaces;

/// <summary>Step 1 draft model for Brand &amp; Identity shared with the Finish Setup wizard.</summary>
public sealed class SetupWizardBrandDraft
{
    /// <summary>Default display name when nothing has been configured yet.</summary>
    public const string DefaultDisplayName = HostBrandSettings.DefaultName;

    /// <summary>Gets or sets the server display name (1–60 characters).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the short plain-text description (up to 200 characters).</summary>
    public string ShortDescription { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the unified <c>u4</c> host-brand adapter is wired.</summary>
    public bool HasUnifiedBrandAdapter { get; set; }

    /// <summary>Gets or sets a value indicating whether a custom brand logo is configured.</summary>
    public bool HasLogo { get; set; }

    /// <summary>Gets or sets the AdminPanel preview URL of any uploaded brand logo.</summary>
    public string? AdminLogoUrl { get; set; }

    /// <summary>Gets the non-empty preview name shown in summary cards.</summary>
    [JsonIgnore]
    public string EffectiveName => string.IsNullOrWhiteSpace(this.Name) ? DefaultDisplayName : this.Name.Trim();
}
