// <copyright file="ISetupWizardService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>
/// Orchestrates loading, step validation/saving, Hub account link actions, skip/resume,
/// and checklist synchronization for the post-login <c>/finish-setup</c> wizard.
/// </summary>
public interface ISetupWizardService
{
    /// <summary>Loads the persisted checklist and wizard completion state.</summary>
    /// <returns>The checklist state.</returns>
    SetupWizardChecklistState LoadChecklist();

    /// <summary>Persists the checklist and wizard completion state.</summary>
    /// <param name="state">The state to save.</param>
    void SaveChecklist(SetupWizardChecklistState state);

    /// <summary>Loads the full 3-step wizard snapshot.</summary>
    /// <param name="isHostComputer">Whether the request originates directly from the host computer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The loaded wizard snapshot.</returns>
    Task<SetupWizardSnapshot> LoadAsync(bool isHostComputer, CancellationToken cancellationToken = default);

    /// <summary>Validates and saves Step 1 (Name &amp; Identity) and updates the checklist.</summary>
    /// <param name="draft">The brand draft.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveStep1BrandAsync(SetupWizardBrandDraft draft, bool isVi, CancellationToken cancellationToken = default);

    /// <summary>Validates and saves Step 1 (Public Address &amp; optional Outbound Email) and updates the checklist.</summary>
    /// <param name="draft">The network and SMTP draft.</param>
    /// <param name="isHostComputer">Whether the caller is on the host computer.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveStep2NetworkAndMailAsync(
        SetupWizardNetworkAndMailDraft draft,
        bool isHostComputer,
        bool isVi,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Safely checks website reachability and whether each enabled season's game port is open
    /// for the configured address (strictly SSRF-safe, bounded timeouts, no proxy/redirects).
    /// </summary>
    /// <param name="network">Step 1 network settings (public address and internal web port).</param>
    /// <param name="seasons">Active season flags determining which game ports to check.</param>
    /// <param name="isVi">Whether Vietnamese messages should be used.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Website and per-season port check results.</returns>
    Task<SetupWizardAddressCheckResult> CheckAddressReachabilityAsync(
        SetupWizardNetworkAndMailDraft network,
        SetupWizardSeasonsDraft seasons,
        bool isVi,
        CancellationToken cancellationToken = default);

    /// <summary>Sends a Step 1 optional SMTP verification test email to <paramref name="recipientEmail"/>.</summary>
    /// <param name="recipientEmail">The destination email address.</param>
    /// <param name="isVi">Whether Vietnamese messages should be used.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The test send outcome.</returns>
    Task<SetupWizardSmtpTestResult> TestStep2SmtpAsync(string recipientEmail, bool isVi, CancellationToken cancellationToken = default);

    /// <summary>Refreshes Step 2 Hub account link status.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The latest link status.</returns>
    Task<SetupWizardHubLinkStatus> RefreshHubLinkStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a Step 2 Hub account PKCE sign-in flow.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The start result.</returns>
    Task<SetupWizardHubLinkStartResult> StartHubLinkAsync(CancellationToken cancellationToken = default);

    /// <summary>Polls an active Step 2 Hub account link session.</summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The poll result.</returns>
    Task<SetupWizardHubLinkPollResult> PollHubLinkAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Unlinks the Step 2 Hub account from this folder.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The unlink result.</returns>
    Task<SetupWizardHubLinkUnlinkResult> UnlinkHubLinkAsync(CancellationToken cancellationToken = default);

    /// <summary>Validates and saves Step 2 active seasons and updates the checklist.</summary>
    /// <param name="draft">The seasons draft.</param>
    /// <param name="hubLink">Current Hub account link status.</param>
    /// <param name="isHostComputer">Whether the caller is on the host computer.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveStep3SeasonsAsync(
        SetupWizardSeasonsDraft draft,
        SetupWizardHubLinkStatus hubLink,
        bool isHostComputer,
        bool isVi,
        CancellationToken cancellationToken = default);

    /// <summary>Validates and saves Step 3 (Payments, Bank QR &amp; VIP) and updates the checklist.</summary>
    /// <param name="draft">The payments draft.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveStep4PaymentsAsync(SetupWizardPaymentsDraft draft, bool isVi, CancellationToken cancellationToken = default);

    /// <summary>Updates the VietQR preview SVG on <paramref name="draft"/> from its bank fields.</summary>
    /// <param name="draft">The payments draft to update.</param>
    void RefreshVietQrPreview(SetupWizardPaymentsDraft draft);

    /// <summary>
    /// Computes the server's Authorised JavaScript origins and Redirect URIs dynamically
    /// from <paramref name="publicAddress"/> and <paramref name="webPort"/> for the host's
    /// own Google OAuth Web Application client.
    /// </summary>
    /// <param name="publicAddress">Public host name or IP address.</param>
    /// <param name="webPort">Public HTTP/website port.</param>
    /// <returns>The computed origins and redirect URIs.</returns>
    SetupWizardPlayerGoogleOAuthEndpoints ComputePlayerGoogleOAuthEndpoints(string? publicAddress, int webPort);

    /// <summary>
    /// Validates and saves Step 3 optional player Google Sign-Up settings (<see cref="WebsiteConfiguration.GoogleClientId"/>)
    /// without ever offering or falling back to HNMO Hub's Google client.
    /// </summary>
    /// <param name="draft">The player Google sign-up draft.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved or skipped.</returns>
    Task<IReadOnlyList<string>> SaveStep3PlayerGoogleAsync(
        SetupWizardPlayerGoogleDraft draft,
        bool isVi,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Validates the host's own player Google OAuth Client ID and checks whether the local website portal
    /// exposes it at <c>/website/settings</c> / <c>/portal/google</c> (without using Hub's Google client).
    /// </summary>
    /// <param name="draft">The player Google sign-up draft.</param>
    /// <param name="network">Step 2 network settings (used for local portal port).</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Test validation outcome.</returns>
    Task<SetupWizardPlayerGoogleTestResult> TestStep3PlayerGoogleAsync(
        SetupWizardPlayerGoogleDraft draft,
        SetupWizardNetworkAndMailDraft network,
        bool isVi,
        CancellationToken cancellationToken = default);

    /// <summary>Persists the current wizard step (1–3) for resume support.</summary>
    /// <param name="step">The step index (1–3).</param>
    /// <returns>The updated checklist state.</returns>
    SetupWizardChecklistState SetCurrentStep(int step);

    /// <summary>Marks the wizard completed and synchronizes checklist completion.</summary>
    /// <param name="syncAllCompletedSteps">Whether to mark all 5 checklist items complete on finish.</param>
    /// <returns>The updated checklist state.</returns>
    SetupWizardChecklistState CompleteWizard(bool syncAllCompletedSteps = true);

    /// <summary>Marks the wizard skipped/dismissed without clearing saved progress.</summary>
    /// <returns>The updated checklist state.</returns>
    SetupWizardChecklistState DismissWizard();

    /// <summary>Clears the dismissed flag so the wizard resumes cleanly.</summary>
    /// <returns>The updated checklist state.</returns>
    SetupWizardChecklistState ResumeWizard();

    /// <summary>Toggles an individual checklist item and persists immediately.</summary>
    /// <param name="key">The checklist key (<c>gameName</c>, <c>webAddress</c>, <c>seasons</c>, <c>payments</c>, or <c>email</c>).</param>
    /// <param name="value">The new checked value.</param>
    /// <returns>The updated checklist state.</returns>
    SetupWizardChecklistState ToggleChecklistItem(string key, bool value);
}

/// <summary>
/// Post-merge adapter seam for Step 1 Brand &amp; Identity (<c>u4-brand-host</c> <c>HostBrandResolver</c>).
/// </summary>
public interface ISetupWizardBrandAdapter
{
    /// <summary>Loads current host brand fields.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The brand draft.</returns>
    Task<SetupWizardBrandDraft> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Validates and saves host brand fields.</summary>
    /// <param name="draft">The brand draft.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveAsync(SetupWizardBrandDraft draft, bool isVi, CancellationToken cancellationToken = default);
}

/// <summary>
/// Post-merge adapter seam for Step 3 HNMO Hub account linking
/// (<c>feat/108-hub-account-link</c> <c>IHostHubLinkService</c> / <c>IDeveloperHubLinkService</c>).
/// </summary>
public interface ISetupWizardHubLinkAdapter
{
    /// <summary>Gets the current offline/cached Hub account link status.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The link status.</returns>
    Task<SetupWizardHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts a PKCE browser link session with HNMO Hub.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The start result including sign-in URL.</returns>
    Task<SetupWizardHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default);

    /// <summary>Polls an active PKCE link session.</summary>
    /// <param name="sessionId">The session identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The poll status.</returns>
    Task<SetupWizardHubLinkPollResult> PollLinkAsync(string sessionId, CancellationToken cancellationToken = default);

    /// <summary>Unlinks the Hub account from this host folder without stopping running servers.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The unlink result.</returns>
    Task<SetupWizardHubLinkUnlinkResult> UnlinkAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Post-merge adapter seam for Step 3 Seasons (<c>feat/108-classic-097d</c> 4-realm host settings).
/// </summary>
public interface ISetupWizardSeasonsAdapter
{
    /// <summary>Loads current 4-season selections.</summary>
    /// <param name="checklist">The persisted checklist state.</param>
    /// <param name="hubLink">Current Hub link status.</param>
    /// <param name="isHostComputer">Whether the caller is on the host computer.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The seasons draft.</returns>
    Task<SetupWizardSeasonsDraft> LoadAsync(
        SetupWizardChecklistState checklist,
        SetupWizardHubLinkStatus hubLink,
        bool isHostComputer,
        CancellationToken cancellationToken = default);

    /// <summary>Validates and saves 4-season selections.</summary>
    /// <param name="draft">The seasons draft.</param>
    /// <param name="checklist">The persisted checklist state.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveAsync(
        SetupWizardSeasonsDraft draft,
        SetupWizardChecklistState checklist,
        bool isVi,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Adapter seam for Step 3 Payments, Bank QR &amp; VIP settings.
/// </summary>
public interface ISetupWizardPaymentsAdapter
{
    /// <summary>Loads current Bank Top-Up (VietQR) and VIP settings.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The payments draft.</returns>
    Task<SetupWizardPaymentsDraft> LoadAsync(CancellationToken cancellationToken = default);

    /// <summary>Validates and saves Bank Top-Up (VietQR) and VIP settings.</summary>
    /// <param name="draft">The payments draft.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Validation errors, or empty when saved.</returns>
    Task<IReadOnlyList<string>> SaveAsync(SetupWizardPaymentsDraft draft, bool isVi, CancellationToken cancellationToken = default);
}

/// <summary>
/// Adapter seam for testing Step 3 optional player Google Sign-Up without external network calls.
/// </summary>
public interface ISetupWizardPlayerGoogleTester
{
    /// <summary>Tests the host's own player Google Client ID configuration and website portal delivery.</summary>
    /// <param name="draft">The player Google sign-up draft.</param>
    /// <param name="network">The network settings.</param>
    /// <param name="isVi">Whether Vietnamese messages should be returned.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The test outcome.</returns>
    Task<SetupWizardPlayerGoogleTestResult> TestAsync(
        SetupWizardPlayerGoogleDraft draft,
        SetupWizardNetworkAndMailDraft network,
        bool isVi,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Adapter seam for safely probing website reachability and enabled season game ports.
/// </summary>
public interface ISetupWizardReachabilityProber
{
    /// <summary>Probes website reachability and the supplied season game ports for <paramref name="publicAddress"/>.</summary>
    /// <param name="publicAddress">Configured public host name or IP address.</param>
    /// <param name="webPort">Configured website port.</param>
    /// <param name="seasonPorts">Enabled season keys paired with their game TCP ports.</param>
    /// <param name="isVi">Whether Vietnamese messages should be used.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The reachability check result.</returns>
    Task<SetupWizardAddressCheckResult> CheckAsync(
        string publicAddress,
        int webPort,
        IReadOnlyList<(string SeasonKey, string Label, int Port)> seasonPorts,
        bool isVi,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Persisted state for the Dashboard <c>#finish-setup-checklist</c> and the
/// <c>/finish-setup</c> wizard (<c>host.setupChecklist</c> / <c>default</c>).
/// </summary>
public sealed class SetupWizardChecklistState
{
    /// <summary>Gets or sets a value indicating whether brand and identity have been configured.</summary>
    public bool GameName { get; set; }

    /// <summary>Gets or sets a value indicating whether the public web address has been configured.</summary>
    public bool WebAddress { get; set; }

    /// <summary>Gets or sets a value indicating whether active seasons have been configured.</summary>
    public bool Seasons { get; set; }

    /// <summary>Gets or sets a value indicating whether payments, VietQR, or VIP have been configured.</summary>
    public bool Payments { get; set; }

    /// <summary>Gets or sets a value indicating whether outbound SMTP email has been configured.</summary>
    public bool Email { get; set; }

    /// <summary>Gets or sets a value indicating whether the 3-step setup wizard was finished.</summary>
    public bool WizardCompleted { get; set; }

    /// <summary>Gets or sets a value indicating whether the host skipped or dismissed the setup wizard prompt.</summary>
    public bool WizardDismissed { get; set; }

    /// <summary>Gets or sets the last visited wizard step (1–3) for resume support.</summary>
    public int CurrentStep { get; set; } = 1;

    /// <summary>
    /// Gets or sets a value indicating whether Classic 0.97d is selected before unified host settings
    /// expose <c>ClassicEnabled</c>.
    /// </summary>
    public bool ClassicSelected { get; set; }

    /// <summary>Gets or sets a value indicating whether the host skipped optional player Google sign-up (default).</summary>
    public bool PlayerGoogleSkipped { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether optional player Google sign-up was saved with a host Client ID.</summary>
    public bool PlayerGoogleConfigured { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the wizard was marked completed.</summary>
    public DateTime? CompletedAtUtc { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the wizard was skipped or dismissed.</summary>
    public DateTime? DismissedAtUtc { get; set; }

    /// <summary>Gets the count of completed checklist items (0–5).</summary>
    [JsonIgnore]
    public int CompletedCount =>
        (this.GameName ? 1 : 0)
        + (this.WebAddress ? 1 : 0)
        + (this.Seasons ? 1 : 0)
        + (this.Payments ? 1 : 0)
        + (this.Email ? 1 : 0);

    /// <summary>Gets a value indicating whether the dashboard should highlight the wizard launch prompt.</summary>
    [JsonIgnore]
    public bool ShouldPromptWizard => !this.WizardCompleted && !this.WizardDismissed;

    /// <summary>Creates a shallow copy of this checklist state.</summary>
    /// <returns>A cloned instance.</returns>
    public SetupWizardChecklistState Clone() => new()
    {
        GameName = this.GameName,
        WebAddress = this.WebAddress,
        Seasons = this.Seasons,
        Payments = this.Payments,
        Email = this.Email,
        WizardCompleted = this.WizardCompleted,
        WizardDismissed = this.WizardDismissed,
        CurrentStep = Math.Clamp(this.CurrentStep, 1, 3),
        ClassicSelected = this.ClassicSelected,
        PlayerGoogleSkipped = this.PlayerGoogleSkipped,
        PlayerGoogleConfigured = this.PlayerGoogleConfigured,
        CompletedAtUtc = this.CompletedAtUtc,
        DismissedAtUtc = this.DismissedAtUtc,
    };
}

/// <summary>Step 1 draft model for Brand &amp; Identity.</summary>
public sealed class SetupWizardBrandDraft
{
    /// <summary>Default display name when nothing has been configured yet.</summary>
    public const string DefaultDisplayName = "HenryN Mu Online";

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

/// <summary>SMTP provider presets for the simplified optional email picker.</summary>
public static class SetupWizardSmtpProviders
{
    /// <summary>Gmail SMTP preset (<c>smtp.gmail.com:587</c>).</summary>
    public const string Gmail = "gmail";

    /// <summary>Outlook / Microsoft 365 SMTP preset (<c>smtp.office365.com:587</c>).</summary>
    public const string Outlook = "outlook";

    /// <summary>Custom SMTP server (expands all SMTP fields).</summary>
    public const string Other = "other";

    /// <summary>Infers the picker choice from a saved SMTP host name.</summary>
    /// <param name="host">The saved SMTP host name.</param>
    /// <returns><see cref="Gmail"/>, <see cref="Outlook"/>, or <see cref="Other"/>.</returns>
    public static string InferFromHost(string? host)
    {
        var normalized = (host ?? string.Empty).Trim();
        if (normalized.Length == 0 || normalized.Equals("smtp.gmail.com", StringComparison.OrdinalIgnoreCase))
        {
            return Gmail;
        }

        if (normalized.Equals("smtp.office365.com", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("smtp-mail.outlook.com", StringComparison.OrdinalIgnoreCase))
        {
            return Outlook;
        }

        return Other;
    }

    /// <summary>Auto-fills SMTP host, port, and username for <see cref="Gmail"/> and <see cref="Outlook"/> presets.</summary>
    /// <param name="draft">The network/mail draft to normalize.</param>
    public static void ApplyPreset(SetupWizardNetworkAndMailDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        switch (draft.SmtpProvider)
        {
            case Gmail:
                draft.SmtpHost = "smtp.gmail.com";
                draft.SmtpPort = 587;
                if (!string.IsNullOrWhiteSpace(draft.SmtpFrom))
                {
                    draft.SmtpUserName = draft.SmtpFrom.Trim();
                }

                break;
            case Outlook:
                draft.SmtpHost = "smtp.office365.com";
                draft.SmtpPort = 587;
                if (!string.IsNullOrWhiteSpace(draft.SmtpFrom))
                {
                    draft.SmtpUserName = draft.SmtpFrom.Trim();
                }

                break;
            default:
                draft.SmtpProvider = Other;
                break;
        }
    }
}

/// <summary>Step 1 draft model for Public Address &amp; optional Outbound Email (SMTP).</summary>
public sealed class SetupWizardNetworkAndMailDraft
{
    /// <summary>Gets or sets the public host name or IP address players use.</summary>
    public string PublicAddress { get; set; } = "localhost";

    /// <summary>Gets or sets the web game port (preserved from host settings).</summary>
    public int WebPort { get; set; } = 8080;

    /// <summary>Gets or sets the optional ConnectServer/GameServer gateway host setting (preserved from host settings).</summary>
    public string GameAddress { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether outbound account verification email is enabled.</summary>
    public bool SmtpEnabled { get; set; }

    /// <summary>Gets or sets the SMTP provider preset (<c>gmail</c>, <c>outlook</c>, or <c>other</c>).</summary>
    public string SmtpProvider { get; set; } = SetupWizardSmtpProviders.Gmail;

    /// <summary>Gets or sets the SMTP server host name.</summary>
    public string SmtpHost { get; set; } = string.Empty;

    /// <summary>Gets or sets the SMTP submission port.</summary>
    public int SmtpPort { get; set; } = 587;

    /// <summary>Gets or sets the sender email address.</summary>
    public string SmtpFrom { get; set; } = string.Empty;

    /// <summary>Gets or sets the optional SMTP authentication user name.</summary>
    public string SmtpUserName { get; set; } = string.Empty;

    /// <summary>Gets or sets a new SMTP password (write-only; blank preserves existing password).</summary>
    public string SmtpPassword { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether a protected SMTP password is already stored.</summary>
    public bool SmtpHasSavedPassword { get; set; }

    /// <summary>Gets or sets the recipient email address for the Step 2 SMTP test action.</summary>
    public string TestRecipientEmail { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the current request came directly from the host computer.</summary>
    public bool IsHostComputer { get; set; }
}

/// <summary>Step 3 draft model for active seasons including Classic 0.97d.</summary>
public sealed class SetupWizardSeasonsDraft
{
    /// <summary>Gets or sets a value indicating whether Season 6.3 is enabled.</summary>
    public bool SeasonSixEnabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether Season 9 is enabled.</summary>
    public bool SeasonNineEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Arena is enabled.</summary>
    public bool ArenaEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether Classic 0.97d is enabled.</summary>
    public bool ClassicEnabled { get; set; }

    /// <summary>Gets or sets a value indicating whether the Season 9 data pack is present.</summary>
    public bool SeasonNineDataAvailable { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether pre-1.0.8 multi-season configuration is grandfathered.</summary>
    public bool GrandfatheredMultiSeason { get; set; }

    /// <summary>Gets or sets a value indicating whether the host is linked to an HNMO Hub account.</summary>
    public bool HubLinked { get; set; }

    /// <summary>Gets or sets a value indicating whether the current request came from the host computer.</summary>
    public bool IsHostComputer { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether Season 6.3 can be toggled off independently while
    /// keeping background AdminPanel and shared services available.
    /// </summary>
    public bool SupportsSeasonSixToggle { get; set; } = true;

    /// <summary>Gets the maximum simultaneous playable seasons allowed by the current HNMO Hub link state.</summary>
    [JsonIgnore]
    public int MaxAllowedActiveSeasons => SeasonAdmissionRules.MaxPlayableSeasons(this.HubLinked);

    /// <summary>Gets the count of currently enabled seasons across all 4 realms.</summary>
    [JsonIgnore]
    public int ActiveSeasonCount =>
        (this.SeasonSixEnabled ? 1 : 0)
        + (this.SeasonNineEnabled ? 1 : 0)
        + (this.ArenaEnabled ? 1 : 0)
        + (this.ClassicEnabled ? 1 : 0);
}

/// <summary>Step 3 draft model for Bank Top-Ups (VietQR) and VIP Tiers.</summary>
public sealed class SetupWizardPaymentsDraft
{
    /// <summary>Gets or sets a value indicating whether bank transfer top-ups (VietQR) are active.</summary>
    public bool BankTopUpsEnabled { get; set; }

    /// <summary>Gets or sets the primary bank BIN (6 digits).</summary>
    public string BankBin { get; set; } = string.Empty;

    /// <summary>Gets or sets the primary bank account number.</summary>
    public string BankAccountNumber { get; set; } = string.Empty;

    /// <summary>Gets or sets the default bank account holder name.</summary>
    public string BankAccountHolder { get; set; } = string.Empty;

    /// <summary>Gets or sets the VND amount per coin.</summary>
    public int VndPerCoin { get; set; } = 1000;

    /// <summary>Gets or sets the minimum top-up in VND.</summary>
    public int MinimumVnd { get; set; } = 10000;

    /// <summary>Gets or sets the coin currency granted for bank top-ups.</summary>
    public CashShopCoinType BankCoinType { get; set; } = CashShopCoinType.WCoinC;

    /// <summary>Gets or sets the 2–10 character transfer description prefix.</summary>
    public string TransferPrefix { get; set; } = "HNMO";

    /// <summary>Gets or sets the number of additional bank accounts preserved on the full Bank Top-ups page.</summary>
    public int ExtraBankAccountCount { get; set; }

    /// <summary>Gets or sets the rendered VietQR preview SVG markup, when bank details are valid.</summary>
    public string? PreviewQrSvg { get; set; }

    /// <summary>Gets or sets the caption shown beneath the VietQR preview.</summary>
    public string PreviewQrCaption { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the VIP Tiers &amp; Coins plug-in is enabled.</summary>
    public bool VipEnabled { get; set; }

    /// <summary>Gets or sets the count of configured VIP tiers.</summary>
    public int VipLevelCount { get; set; }

    /// <summary>Gets or sets the localized summary of configured VIP tiers.</summary>
    public string VipSummaryText { get; set; } = string.Empty;
}

/// <summary>Combined snapshot loaded by the <c>/finish-setup</c> wizard.</summary>
public sealed class SetupWizardSnapshot
{
    /// <summary>Gets or sets the shared checklist and wizard progress state.</summary>
    public SetupWizardChecklistState Checklist { get; set; } = new();

    /// <summary>Gets or sets Step 1 brand fields.</summary>
    public SetupWizardBrandDraft Brand { get; set; } = new();

    /// <summary>Gets or sets Step 2 public address and SMTP fields.</summary>
    public SetupWizardNetworkAndMailDraft NetworkAndMail { get; set; } = new();

    /// <summary>Gets or sets Step 3 Hub account link status.</summary>
    public SetupWizardHubLinkStatus HubLink { get; set; } = new(false, null, null, [], null, "unlinked", false);

    /// <summary>Gets or sets Step 3 seasons selection.</summary>
    public SetupWizardSeasonsDraft Seasons { get; set; } = new();

    /// <summary>Gets or sets Step 3 optional player Google Sign-Up settings.</summary>
    public SetupWizardPlayerGoogleDraft PlayerGoogle { get; set; } = new();

    /// <summary>Gets or sets Step 3 payments, VietQR, and VIP settings.</summary>
    public SetupWizardPaymentsDraft Payments { get; set; } = new();

    /// <summary>Gets or sets a value indicating whether the request came directly from the host computer.</summary>
    public bool IsHostComputer { get; set; }
}

/// <summary>Result of sending an optional SMTP verification test message.</summary>
/// <param name="Succeeded">Whether the SMTP send succeeded.</param>
/// <param name="MessageEn">English summary message.</param>
/// <param name="MessageVi">Vietnamese summary message.</param>
public sealed record SetupWizardSmtpTestResult(bool Succeeded, string MessageEn, string MessageVi);

/// <summary>Port reachability check outcome for a single enabled season.</summary>
/// <param name="SeasonKey">Canonical season key (<c>s6</c>, <c>s9</c>, <c>arena</c>, or <c>classic</c>).</param>
/// <param name="Label">Display label (e.g. <c>Season 6.3</c>).</param>
/// <param name="Port">Checked TCP game port.</param>
/// <param name="IsOpen">Whether a TCP connection succeeded within the timeout.</param>
/// <param name="MessageEn">English status message.</param>
/// <param name="MessageVi">Vietnamese status message.</param>
public sealed record SetupWizardPortCheckResult(
    string SeasonKey,
    string Label,
    int Port,
    bool IsOpen,
    string MessageEn,
    string MessageVi);

/// <summary>Combined result of checking website reachability and enabled season game ports.</summary>
/// <param name="TargetAddress">Normalized target host/IP checked.</param>
/// <param name="WebsiteReachable">Whether the website port responded cleanly.</param>
/// <param name="WebsitePort">Website port checked.</param>
/// <param name="Blocked">Whether the check was refused for safety (e.g. private/internal/invalid host).</param>
/// <param name="SummaryEn">English summary message.</param>
/// <param name="SummaryVi">Vietnamese summary message.</param>
/// <param name="SeasonPorts">Per-season TCP port probe outcomes for enabled seasons.</param>
public sealed record SetupWizardAddressCheckResult(
    string TargetAddress,
    bool WebsiteReachable,
    int WebsitePort,
    bool Blocked,
    string SummaryEn,
    string SummaryVi,
    IReadOnlyList<SetupWizardPortCheckResult> SeasonPorts);

/// <summary>
/// Safe offline-verifiable summary of the HNMO Hub account link shown in Step 3.
/// Matches the Item 3 Hub-link status shape with zero secret tokens.
/// </summary>
/// <param name="IsLinked">Whether the host folder has a valid Hub account link.</param>
/// <param name="MaskedEmail">Masked account email when linked; otherwise <see langword="null"/>.</param>
/// <param name="AccountId">Hub account ID when linked; otherwise <see langword="null"/>.</param>
/// <param name="AuthMethods">Verified authentication methods (e.g. <c>google</c>).</param>
/// <param name="LinkedAtUtc">UTC timestamp when linked, if available.</param>
/// <param name="Reason">Short diagnostic status code.</param>
/// <param name="IsServiceWired">Whether the Item 3 interactive PKCE link service is wired.</param>
public sealed record SetupWizardHubLinkStatus(
    bool IsLinked,
    string? MaskedEmail,
    string? AccountId,
    IReadOnlyList<string> AuthMethods,
    DateTimeOffset? LinkedAtUtc,
    string Reason,
    bool IsServiceWired);

/// <summary>Result of starting an interactive Hub account PKCE sign-in session.</summary>
/// <param name="Started">Whether a sign-in session started.</param>
/// <param name="SessionId">Session identifier for polling.</param>
/// <param name="StartUrl">Browser sign-in URL returned by Hub.</param>
/// <param name="RetryAfterSeconds">Recommended poll cadence in seconds.</param>
/// <param name="ErrorEn">Optional English error message.</param>
/// <param name="ErrorVi">Optional Vietnamese error message.</param>
public sealed record SetupWizardHubLinkStartResult(
    bool Started,
    string? SessionId,
    string? StartUrl,
    int RetryAfterSeconds,
    string? ErrorEn = null,
    string? ErrorVi = null);

/// <summary>Result of polling an interactive Hub account sign-in session.</summary>
/// <param name="Status">Poll status (<c>pending</c>, <c>linked</c>, <c>expired</c>, or <c>error</c>).</param>
/// <param name="RetryAfterSeconds">Suggested wait seconds before next poll.</param>
/// <param name="LinkStatus">Updated link status when <c>linked</c>.</param>
/// <param name="ErrorEn">Optional English error message.</param>
/// <param name="ErrorVi">Optional Vietnamese error message.</param>
public sealed record SetupWizardHubLinkPollResult(
    string Status,
    int RetryAfterSeconds,
    SetupWizardHubLinkStatus? LinkStatus = null,
    string? ErrorEn = null,
    string? ErrorVi = null);

/// <summary>Result of unlinking the Hub account from the host folder.</summary>
/// <param name="Ok">Whether unlink succeeded.</param>
/// <param name="ErrorEn">Optional English error message.</param>
/// <param name="ErrorVi">Optional Vietnamese error message.</param>
public sealed record SetupWizardHubLinkUnlinkResult(
    bool Ok,
    string? ErrorEn = null,
    string? ErrorVi = null);

/// <summary>Step 3 optional draft model for player Google Sign-Up using the host's own OAuth Client ID.</summary>
public sealed class SetupWizardPlayerGoogleDraft
{
    /// <summary>
    /// Gets or sets a value indicating whether player Google sign-up is enabled.
    /// Defaults to <see langword="false"/> (Skip is the default).
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Gets or sets the host's own Google Cloud OAuth Web Application Client ID
    /// stored on <c>WebsiteConfiguration.GoogleClientId</c>. Never populated from HNMO Hub.
    /// </summary>
    public string ClientId { get; set; } = string.Empty;
}

/// <summary>Dynamically computed Google Cloud OAuth origins and redirect URIs for this host's website portal.</summary>
/// <param name="PublicWebOrigin">Primary normalized public website origin.</param>
/// <param name="AuthorizedJavaScriptOrigins">Authorised JavaScript origins for Google Cloud Console.</param>
/// <param name="AuthorizedRedirectUris">Authorised redirect / portal callback URIs for Google Cloud Console.</param>
public sealed record SetupWizardPlayerGoogleOAuthEndpoints(
    string PublicWebOrigin,
    IReadOnlyList<string> AuthorizedJavaScriptOrigins,
    IReadOnlyList<string> AuthorizedRedirectUris);

/// <summary>Result of testing the host's Step 3 player Google Sign-Up configuration.</summary>
/// <param name="Succeeded">Whether validation / portal check succeeded.</param>
/// <param name="MessageEn">English outcome message.</param>
/// <param name="MessageVi">Vietnamese outcome message.</param>
public sealed record SetupWizardPlayerGoogleTestResult(bool Succeeded, string MessageEn, string MessageVi);
