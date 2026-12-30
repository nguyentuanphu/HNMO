// <copyright file="CrossHostArenaOptInService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.GameLogic;

/// <summary>
/// Manages Admin Panel opt-in and mandatory 3-point Host Disclaimer consent for the
/// Cross-Host Giao Luu Arena (<c>cross-host-arena</c>), strictly fail-closed on Hub master switch
/// and verified Google account linkage.
/// </summary>
public sealed class CrossHostArenaOptInService
{
    /// <summary>Current version of the 3-point Host Disclaimer.</summary>
    public const string HostDisclaimerVersion = "2026-12-30.v1";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        WriteIndented = true,
    };

    private readonly string _stateFilePath;
    private readonly Func<bool> _hubEnabledProvider;
    private readonly Func<bool> _googleLinkedProvider;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly object _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CrossHostArenaOptInService"/> class.
    /// </summary>
    /// <param name="stateFilePath">Optional local state file path; defaults to <c>save/cross-host-arena-opt-in.json</c>.</param>
    /// <param name="hubEnabledProvider">Optional Hub master switch provider (defaults to <c>false</c> fail-closed).</param>
    /// <param name="googleLinkedProvider">Optional verified Google link provider (defaults to <see cref="DeveloperHub.IsHostLinkedToHub"/>).</param>
    /// <param name="utcNow">Optional UTC clock override for tests.</param>
    public CrossHostArenaOptInService(
        string? stateFilePath = null,
        Func<bool>? hubEnabledProvider = null,
        Func<bool>? googleLinkedProvider = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        this._stateFilePath = string.IsNullOrWhiteSpace(stateFilePath)
            ? ResolveDefaultPath()
            : stateFilePath;
        this._hubEnabledProvider = hubEnabledProvider ?? (() => false);
        this._googleLinkedProvider = googleLinkedProvider ?? (() => DeveloperHub.IsHostLinkedToHub().IsLinked);
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
    }

    /// <summary>Creates the default singleton instance.</summary>
    /// <returns>A configured <see cref="CrossHostArenaOptInService"/>.</returns>
    public static CrossHostArenaOptInService CreateDefault() => new();

    /// <summary>Loads the current Cross-Host Arena opt-in viewmodel with fail-closed Hub and Google gates applied.</summary>
    /// <returns>The evaluated <see cref="CrossHostArenaViewModel"/>.</returns>
    public CrossHostArenaViewModel LoadViewModel()
    {
        var hubEnabled = this._hubEnabledProvider();
        var googleLinked = this._googleLinkedProvider();
        var state = this.LoadState();

        return new CrossHostArenaViewModel
        {
            HubEnabled = hubEnabled,
            IsVerifiedGoogleLinked = googleLinked,
            State = state,
        };
    }

    /// <summary>
    /// Saves the host's opt-in choice and explicit 3-point Host Disclaimer consent.
    /// Fails closed when Hub master switch is OFF, Google is not linked, or consent is missing when opting in.
    /// </summary>
    /// <param name="optIn">Whether the host opts in.</param>
    /// <param name="disclaimerAccepted">Whether the host explicitly checked the 3-point disclaimer consent.</param>
    /// <param name="errorMessage">Localized error message on rejection, or <c>null</c> on success.</param>
    /// <param name="isVi">Whether to return Vietnamese error text.</param>
    /// <returns><c>true</c> if saved; otherwise <c>false</c>.</returns>
    public bool TrySaveOptIn(bool optIn, bool disclaimerAccepted, out string? errorMessage, bool isVi = false)
    {
        errorMessage = null;
        if (!this._hubEnabledProvider() || !this._googleLinkedProvider())
        {
            errorMessage = isVi
                ? "Cross-Host Arena hiện chưa được mở cho máy chủ này."
                : "Cross-Host Arena is currently unavailable for this server.";
            return false;
        }

        if (optIn && !disclaimerAccepted)
        {
            errorMessage = isVi
                ? "Vui lòng đọc và đồng ý đầy đủ 3 điều khoản miễn trừ trách nhiệm trước khi tham gia."
                : "Please accept the 3-point Host Disclaimer before opting in.";
            return false;
        }

        var now = this._utcNow();
        lock (this._sync)
        {
            var current = this.LoadStateUnsafe();
            var next = new CrossHostOptInState
            {
                OptedIn = optIn,
                DisclaimerAccepted = disclaimerAccepted || current.DisclaimerAccepted,
                DisclaimerVersion = disclaimerAccepted
                    ? HostDisclaimerVersion
                    : current.DisclaimerVersion,
                DisclaimerAcceptedAtUtc = disclaimerAccepted
                    ? (current.DisclaimerAcceptedAtUtc ?? now)
                    : current.DisclaimerAcceptedAtUtc,
            };

            var directory = Path.GetDirectoryName(this._stateFilePath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(next, JsonOptions);
            File.WriteAllText(this._stateFilePath, json, Encoding.UTF8);
        }

        return true;
    }

    /// <summary>Loads persisted opt-in state.</summary>
    /// <returns>The <see cref="CrossHostOptInState"/>.</returns>
    public CrossHostOptInState LoadState()
    {
        lock (this._sync)
        {
            return this.LoadStateUnsafe();
        }
    }

    private static string ResolveDefaultPath()
    {
        var stateFile = DeveloperHub.StateFile;
        var directory = !string.IsNullOrWhiteSpace(stateFile)
            ? Path.GetDirectoryName(stateFile)
            : null;
        if (string.IsNullOrWhiteSpace(directory))
        {
            directory = Path.Combine(AppContext.BaseDirectory, "save");
        }

        return Path.Combine(directory, "cross-host-arena-opt-in.json");
    }

    private CrossHostOptInState LoadStateUnsafe()
    {
        if (!File.Exists(this._stateFilePath))
        {
            return new CrossHostOptInState();
        }

        try
        {
            var json = File.ReadAllText(this._stateFilePath, Encoding.UTF8);
            return JsonSerializer.Deserialize<CrossHostOptInState>(json, JsonOptions) ?? new CrossHostOptInState();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return new CrossHostOptInState();
        }
    }

    /// <summary>Viewmodel for the Cross-Host Arena Opt-In page.</summary>
    public sealed class CrossHostArenaViewModel
    {
        /// <summary>Gets or sets whether Hub master switch <c>crossHostArena.enabled</c> is ON.</summary>
        public bool HubEnabled { get; set; }

        /// <summary>Gets or sets whether the host has linked a verified Google account.</summary>
        public bool IsVerifiedGoogleLinked { get; set; }

        /// <summary>Gets a value indicating whether the host can configure Cross-Host Arena.</summary>
        public bool CanConfigure => this.HubEnabled && this.IsVerifiedGoogleLinked;

        /// <summary>Gets or sets the persisted opt-in and consent state.</summary>
        public CrossHostOptInState State { get; set; } = new();
    }

    /// <summary>Persisted Cross-Host Arena opt-in and Host Disclaimer consent state.</summary>
    public sealed class CrossHostOptInState
    {
        /// <summary>Gets or sets whether the host opted in to Cross-Host Arena.</summary>
        [JsonPropertyName("optedIn")]
        public bool OptedIn { get; set; }

        /// <summary>Gets or sets whether the host accepted the 3-point Host Disclaimer.</summary>
        [JsonPropertyName("disclaimerAccepted")]
        public bool DisclaimerAccepted { get; set; }

        /// <summary>Gets or sets the accepted disclaimer version.</summary>
        [JsonPropertyName("disclaimerVersion")]
        public string? DisclaimerVersion { get; set; }

        /// <summary>Gets or sets the UTC timestamp when consent was recorded.</summary>
        [JsonPropertyName("disclaimerAcceptedAtUtc")]
        public DateTimeOffset? DisclaimerAcceptedAtUtc { get; set; }
    }
}
