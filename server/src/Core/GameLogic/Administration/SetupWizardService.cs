// <copyright file="SetupWizardService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.IO;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;

/// <summary>
/// Rules, validation, safe shared-checklist persistence, and bounded Hub-link polling for the
/// quick 3-step and full 5-step host setup wizard.
/// </summary>
public static class SetupWizardService
{
    private const int MinServerNameLength = 3;
    private const int MaxServerNameLength = 40;
    private const int MaxDescriptionLength = 200;
    private const int MaxAtomicMoveAttempts = 5;
    private const int AtomicMoveRetryDelayMs = 25;

    private static readonly Lock FileGate = new();

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly HashSet<string> PlaceholderServerNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "hnmo",
        "hnmo server",
        "my mu server",
        "default",
        "default server",
        "server",
        "mu online",
        "muonline",
        "mu server",
        "change me",
        "example",
        "example server",
        "localhost",
    };

    private static readonly SetupWizardStep[] QuickSteps =
    [
        SetupWizardStep.SeasonsAndHub,
        SetupWizardStep.ServerNameAndPresets,
        SetupWizardStep.SafetyAndFinish,
    ];

    private static readonly SetupWizardStep[] FullSteps =
    [
        SetupWizardStep.SeasonsAndHub,
        SetupWizardStep.ServerNameAndPresets,
        SetupWizardStep.AddressAndEmail,
        SetupWizardStep.GoogleSignIn,
        SetupWizardStep.SafetyAndFinish,
    ];

    /// <summary>Gets the default short timeout for DNS/HTTP/TCP reachability probes.</summary>
    public static TimeSpan DefaultProbeTimeout { get; } = TimeSpan.FromSeconds(3);

    /// <summary>Selects quick 3-step vs full 5-step mode.</summary>
    /// <param name="completedOnce">True after the wizard has been completed at least once.</param>
    /// <param name="explicitFullRequest">True when the host explicitly requested the full wizard.</param>
    /// <param name="jumpTarget">Optional target step when opening the wizard directly to a step.</param>
    /// <returns>The resolved <see cref="SetupWizardMode"/>.</returns>
    public static SetupWizardMode ResolveMode(bool completedOnce, bool explicitFullRequest, SetupWizardStep? jumpTarget = null)
        => completedOnce
            || explicitFullRequest
            || jumpTarget is SetupWizardStep.AddressAndEmail or SetupWizardStep.GoogleSignIn
                ? SetupWizardMode.Full5Step
                : SetupWizardMode.Quick3Step;

    /// <summary>Gets the ordered steps for <paramref name="mode"/>.</summary>
    /// <param name="mode">The wizard mode.</param>
    /// <returns>Ordered list of steps.</returns>
    public static IReadOnlyList<SetupWizardStep> GetSteps(SetupWizardMode mode)
        => mode == SetupWizardMode.Full5Step ? FullSteps : QuickSteps;

    /// <summary>
    /// Loads the shared computer-wide checklist. Preserves a damaged/corrupt file aside without throwing
    /// or overwriting other seasons, and runs one-time takeover of old per-season progress when present.
    /// </summary>
    /// <param name="filePath">Path to the checklist JSON file beside host settings.</param>
    /// <param name="legacyPerSeasonProgress">Optional old per-season completed steps for one-time takeover.</param>
    /// <param name="preservedCorruptPath">Receives the preserved damaged-copy path if corruption was detected.</param>
    /// <returns>The loaded or freshly created <see cref="SetupChecklistDocument"/>.</returns>
    public static SetupChecklistDocument LoadChecklist(
        string filePath,
        IReadOnlyDictionary<string, IEnumerable<SetupWizardStep>>? legacyPerSeasonProgress,
        out string? preservedCorruptPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        preservedCorruptPath = null;

        lock (FileGate)
        {
            SetupChecklistDocument doc;
            if (!File.Exists(filePath))
            {
                doc = new SetupChecklistDocument();
            }
            else
            {
                try
                {
                    var json = File.ReadAllText(filePath, Encoding.UTF8);
                    doc = JsonSerializer.Deserialize<SetupChecklistDocument>(json, JsonOptions)
                        ?? throw new JsonException("Checklist deserialized to null.");
                    doc.CompletedSteps ??= new(StringComparer.Ordinal);
                    doc.ExplicitlyUncheckedSteps ??= new(StringComparer.Ordinal);
                    doc.PendingPresets ??= new(StringComparer.OrdinalIgnoreCase);
                    doc.PresetSkipReasons ??= new(StringComparer.OrdinalIgnoreCase);
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    preservedCorruptPath = PreserveDamagedCopy(filePath);
                    doc = new SetupChecklistDocument();
                }
            }

            if (!doc.LegacyTakeoverDone && legacyPerSeasonProgress is not null)
            {
                foreach (var steps in legacyPerSeasonProgress.Values)
                {
                    if (steps is null)
                    {
                        continue;
                    }

                    foreach (var step in steps)
                    {
                        var key = step.ToString();
                        if (!doc.ExplicitlyUncheckedSteps.Contains(key))
                        {
                            doc.CompletedSteps.Add(key);
                        }
                    }
                }

                doc.LegacyTakeoverDone = true;
                SaveChecklistCore(filePath, doc);
            }

            return doc;
        }
    }

    /// <summary>Saves the shared checklist atomically via temp file replacement with brief retry.</summary>
    /// <param name="filePath">Target checklist path.</param>
    /// <param name="document">Checklist document to persist.</param>
    public static void SaveChecklist(string filePath, SetupChecklistDocument document)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(document);

        lock (FileGate)
        {
            SaveChecklistCore(filePath, document);
        }
    }

    /// <summary>
    /// Credits completion from existing host state without overriding steps the host explicitly unchecked.
    /// </summary>
    /// <param name="document">Checklist document to update.</param>
    /// <param name="hasCustomServerName">True when a valid custom server name is saved.</param>
    /// <param name="hasNonLocalPublicAddress">True when a non-local public address is configured.</param>
    /// <param name="outboundEmailEnabled">True when outbound email is saved enabled.</param>
    public static void ApplyCreditedCompletions(
        SetupChecklistDocument document,
        bool hasCustomServerName,
        bool hasNonLocalPublicAddress,
        bool outboundEmailEnabled)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (hasCustomServerName)
        {
            CreditStep(document, SetupWizardStep.ServerNameAndPresets);
        }

        if (hasNonLocalPublicAddress || outboundEmailEnabled)
        {
            CreditStep(document, SetupWizardStep.AddressAndEmail);
        }
    }

    /// <summary>Updates a checklist step's checked state, remembering explicit unchecks.</summary>
    /// <param name="document">Checklist document.</param>
    /// <param name="step">Target step.</param>
    /// <param name="isChecked">Desired checked state.</param>
    public static void SetStepChecked(SetupChecklistDocument document, SetupWizardStep step, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(document);
        var key = step.ToString();
        if (isChecked)
        {
            document.ExplicitlyUncheckedSteps.Remove(key);
            document.CompletedSteps.Add(key);
        }
        else
        {
            document.CompletedSteps.Remove(key);
            document.ExplicitlyUncheckedSteps.Add(key);
        }
    }

    /// <summary>Validates active season selection according to Step 1 rules.</summary>
    /// <param name="selectedSeasons">Selected season set.</param>
    /// <param name="isHostComputer">True when the request originates from the host computer itself.</param>
    /// <param name="hasSeason9DataPack">True when the Season 9 data pack is installed.</param>
    /// <param name="isHubLinked">True when the host is linked to a Hub account.</param>
    /// <param name="wasGrandfathered">True when an unlinked host was grandfathered for multiple seasons.</param>
    /// <returns>The <see cref="SetupSeasonValidationResult"/>.</returns>
    public static SetupSeasonValidationResult ValidateSeasons(
        IReadOnlyCollection<SetupSeasonId> selectedSeasons,
        bool isHostComputer,
        bool hasSeason9DataPack,
        bool isHubLinked,
        bool wasGrandfathered)
    {
        ArgumentNullException.ThrowIfNull(selectedSeasons);

        if (!isHostComputer)
        {
            return new(
                false,
                false,
                "Active seasons can only be changed from the host computer.",
                "Chỉ server gốc mới có thể thay đổi danh sách season hoạt động.");
        }

        var distinct = selectedSeasons.ToHashSet();
        var hasPlayable = distinct.Contains(SetupSeasonId.Season63)
            || distinct.Contains(SetupSeasonId.Season9)
            || distinct.Contains(SetupSeasonId.Classic);

        if (!hasPlayable)
        {
            return new(
                false,
                false,
                "Select at least one playable season (Season 6.3, Season 9, or Classic).",
                "Vui lòng chọn ít nhất một season chơi được (Season 6.3, Season 9 hoặc Classic).");
        }

        if (distinct.Contains(SetupSeasonId.Season9) && !hasSeason9DataPack)
        {
            return new(
                false,
                distinct.Contains(SetupSeasonId.Classic),
                "Season 9 requires the Season 9 data pack.",
                "Season 9 yêu cầu gói dữ liệu Season 9.");
        }

        if (!isHubLinked && !wasGrandfathered && distinct.Count > 1)
        {
            return new(
                false,
                distinct.Contains(SetupSeasonId.Classic),
                "Unlinked hosts can enable only one season. Link a Hub account to unlock all four.",
                "Máy chưa liên kết chỉ bật được một season. Liên kết tài khoản Hub để mở cả bốn.");
        }

        return new(true, distinct.Contains(SetupSeasonId.Classic), string.Empty, string.Empty);
    }

    /// <summary>Runs bounded status polling for Hub host-account linking, stopping immediately on terminal states.</summary>
    /// <param name="pollOnce">Delegate returning one poll status.</param>
    /// <param name="maxPolls">Maximum number of poll calls (clamped to at least 1).</param>
    /// <param name="delay">Delay between pending polls.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The <see cref="HubLinkPollResult"/>.</returns>
    public static async Task<HubLinkPollResult> PollHubLinkAsync(
        Func<CancellationToken, Task<HubLinkPollStatus>> pollOnce,
        int maxPolls,
        TimeSpan delay,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pollOnce);
        var limit = Math.Max(1, maxPolls);

        for (var attempt = 1; attempt <= limit; attempt++)
        {
            var status = await pollOnce(cancellationToken).ConfigureAwait(false);
            if (IsTerminalHubLinkStatus(status))
            {
                return new HubLinkPollResult(status, attempt, true);
            }

            if (attempt < limit && delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            }
        }

        return new HubLinkPollResult(HubLinkPollStatus.Pending, limit, false);
    }

    /// <summary>Returns whether a Hub link poll status is terminal.</summary>
    /// <param name="status">The poll status.</param>
    /// <returns><c>true</c> for linked, refused, expired, invalid, replay, not-found, or error.</returns>
    public static bool IsTerminalHubLinkStatus(HubLinkPollStatus status)
        => status is HubLinkPollStatus.Linked
            or HubLinkPollStatus.Refused
            or HubLinkPollStatus.Expired
            or HubLinkPollStatus.Invalid
            or HubLinkPollStatus.Replay
            or HubLinkPollStatus.NotFound
            or HubLinkPollStatus.Error;

    /// <summary>Validates and sanitizes a server name according to the unified Step 2 rule.</summary>
    /// <param name="rawName">Candidate server name.</param>
    /// <param name="existingSavedName">Optional existing saved legacy name (may exceed 40 characters).</param>
    /// <returns>The <see cref="SetupValidationResult"/>.</returns>
    public static SetupValidationResult ValidateServerName(string? rawName, string? existingSavedName = null)
    {
        var sanitized = StripControlAndDirectionChars(rawName ?? string.Empty).Trim();

        if (sanitized.Contains('<', StringComparison.Ordinal) || sanitized.Contains('>', StringComparison.Ordinal))
        {
            return new(
                false,
                null,
                "Server name cannot contain '<' or '>'.",
                "Tên server không được chứa '<' hoặc '>'.");
        }

        if (sanitized.Length < MinServerNameLength)
        {
            return new(
                false,
                null,
                "Server name must be at least 3 characters.",
                "Tên server phải dài ít nhất 3 ký tự.");
        }

        if (PlaceholderServerNames.Contains(sanitized))
        {
            return new(
                false,
                null,
                "Please choose a custom server name instead of a default placeholder.",
                "Vui lòng đặt tên server riêng thay vì tên mặc định.");
        }

        var existingSanitized = existingSavedName is null
            ? null
            : StripControlAndDirectionChars(existingSavedName).Trim();

        var matchesLegacyLongName = sanitized.Length > MaxServerNameLength
            && existingSanitized is not null
            && string.Equals(sanitized, existingSanitized, StringComparison.Ordinal);

        if (sanitized.Length > MaxServerNameLength && !matchesLegacyLongName)
        {
            return new(
                false,
                null,
                "Server name must be 40 characters or fewer.",
                "Tên server tối đa 40 ký tự.");
        }

        return new(true, sanitized, string.Empty, string.Empty);
    }

    /// <summary>Validates optional plain-text server description (max 200 chars, no angle brackets or control chars).</summary>
    /// <param name="rawDescription">Candidate description.</param>
    /// <returns>The <see cref="SetupValidationResult"/>.</returns>
    public static SetupValidationResult ValidateDescription(string? rawDescription)
    {
        if (string.IsNullOrEmpty(rawDescription))
        {
            return new(true, string.Empty, string.Empty, string.Empty);
        }

        if (rawDescription.Contains('<', StringComparison.Ordinal)
            || rawDescription.Contains('>', StringComparison.Ordinal)
            || rawDescription.Any(char.IsControl))
        {
            return new(
                false,
                null,
                "Description must be plain text without '<', '>', or control characters.",
                "Mô tả chỉ được dùng văn bản thuần, không chứa '<', '>' hoặc ký tự điều khiển.");
        }

        var trimmed = rawDescription.Trim();
        if (trimmed.Length > MaxDescriptionLength)
        {
            return new(
                false,
                null,
                "Description must be 200 characters or fewer.",
                "Mô tả tối đa 200 ký tự.");
        }

        return new(true, trimmed, string.Empty, string.Empty);
    }

    /// <summary>Returns whether skipping Step 2 or finishing the wizard is allowed (requires a saved custom server name).</summary>
    /// <param name="document">Checklist document.</param>
    /// <returns><c>true</c> if a valid custom server name has been saved.</returns>
    public static bool CanSkipOrFinishServerNameStep(SetupChecklistDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return !string.IsNullOrWhiteSpace(document.CustomServerName)
            && ValidateServerName(document.CustomServerName, document.CustomServerName).IsValid;
    }

    /// <summary>Processes a difficulty preset selection in Step 2 and always resets the dropdown to keep-as-is.</summary>
    /// <param name="document">Checklist document.</param>
    /// <param name="mode">Current wizard mode.</param>
    /// <param name="season">Target season.</param>
    /// <param name="preset">Selected difficulty preset.</param>
    /// <param name="seasonHasRealCharacters">True when real player characters already exist in that season.</param>
    /// <param name="ratesAlreadyChanged">True when the host already customized rates.</param>
    /// <param name="confirmedOverwrite">True when the host explicitly confirmed overwriting rates in 5-step mode.</param>
    /// <returns>The <see cref="SetupPresetDecision"/>.</returns>
    public static SetupPresetDecision ApplyPresetSelection(
        SetupChecklistDocument document,
        SetupWizardMode mode,
        SetupSeasonId season,
        SetupDifficultyPreset preset,
        bool seasonHasRealCharacters,
        bool ratesAlreadyChanged,
        bool confirmedOverwrite = false)
    {
        ArgumentNullException.ThrowIfNull(document);

        if (preset == SetupDifficultyPreset.KeepAsIs)
        {
            return new(false, false, null, SetupDifficultyPreset.KeepAsIs);
        }

        var key = season.ToString();
        if (mode == SetupWizardMode.Quick3Step)
        {
            if (seasonHasRealCharacters)
            {
                const string reason = "skipped: real characters already exist";
                document.PendingPresets.Remove(key);
                document.PresetSkipReasons[key] = reason;
                return new(false, false, reason, SetupDifficultyPreset.KeepAsIs);
            }

            if (ratesAlreadyChanged)
            {
                const string reason = "skipped: rates already changed";
                document.PendingPresets.Remove(key);
                document.PresetSkipReasons[key] = reason;
                return new(false, false, reason, SetupDifficultyPreset.KeepAsIs);
            }

            document.PresetSkipReasons.Remove(key);
            document.PendingPresets[key] = preset.ToString();
            return new(true, false, null, SetupDifficultyPreset.KeepAsIs);
        }

        if (seasonHasRealCharacters && !confirmedOverwrite)
        {
            return new(false, true, null, SetupDifficultyPreset.KeepAsIs);
        }

        document.PresetSkipReasons.Remove(key);
        document.PendingPresets.Remove(key);
        return new(true, false, null, SetupDifficultyPreset.KeepAsIs);
    }

    /// <summary>Consumes a pending 3-step preset once on first season load, auto-skipping if characters exist or rates changed.</summary>
    /// <param name="document">Checklist document.</param>
    /// <param name="season">Season loading for the first time.</param>
    /// <param name="seasonHasRealCharacters">True when real player characters exist.</param>
    /// <param name="ratesAlreadyChanged">True when rates were already changed by the host.</param>
    /// <returns>The preset to apply, or <c>null</c> if none or skipped.</returns>
    public static SetupDifficultyPreset? ConsumePendingPresetOnFirstLoad(
        SetupChecklistDocument document,
        SetupSeasonId season,
        bool seasonHasRealCharacters,
        bool ratesAlreadyChanged)
    {
        ArgumentNullException.ThrowIfNull(document);
        var key = season.ToString();
        if (!document.PendingPresets.Remove(key, out var raw))
        {
            return null;
        }

        if (seasonHasRealCharacters)
        {
            document.PresetSkipReasons[key] = "skipped: real characters already exist";
            return null;
        }

        if (ratesAlreadyChanged)
        {
            document.PresetSkipReasons[key] = "skipped: rates already changed";
            return null;
        }

        return Enum.TryParse<SetupDifficultyPreset>(raw, true, out var preset) && preset != SetupDifficultyPreset.KeepAsIs
            ? preset
            : null;
    }

    /// <summary>Validates public address, web port (1-65535), and game address (empty, public, domain, or IPv4).</summary>
    /// <param name="publicAddress">Public host or IP address.</param>
    /// <param name="webPort">Web server port.</param>
    /// <param name="gameAddress">Optional game address.</param>
    /// <returns>The <see cref="SetupValidationResult"/>.</returns>
    public static SetupValidationResult ValidateNetworkEndpoint(string? publicAddress, int webPort, string? gameAddress)
    {
        var pub = (publicAddress ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(pub) || !IsValidDomainOrIp(pub))
        {
            return new(
                false,
                null,
                "Public address must be a valid domain name or IP address.",
                "Địa chỉ công khai phải là tên miền hoặc địa chỉ IP hợp lệ.");
        }

        if (webPort is < 1 or > 65535)
        {
            return new(
                false,
                null,
                "Web port must be between 1 and 65535.",
                "Cổng web phải nằm trong khoảng 1 đến 65535.");
        }

        var game = (gameAddress ?? string.Empty).Trim();
        if (!string.IsNullOrEmpty(game)
            && !string.Equals(game, "public", StringComparison.OrdinalIgnoreCase)
            && !IsValidDomainOrIpv4(game))
        {
            return new(
                false,
                null,
                "Game address must be empty, 'public', a domain name, or an IPv4 address.",
                "Địa chỉ game phải để trống, 'public', tên miền hoặc địa chỉ IPv4.");
        }

        return new(true, pub, string.Empty, string.Empty);
    }

    /// <summary>
    /// Returns whether an outgoing call or probe may connect to <paramref name="address"/>.
    /// Only public routable addresses are allowed; loopback, unspecified, private, link-local,
    /// shared/CGNAT, multicast, reserved, documentation, and special IPv6 notations are refused.
    /// </summary>
    /// <param name="address">Resolved IP address.</param>
    /// <returns><c>true</c> if the address is public and allowed.</returns>
    public static bool IsProbeAddressAllowed(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);

        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address)
            || address.Equals(IPAddress.Any)
            || address.Equals(IPAddress.IPv6Any))
        {
            return false;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            Span<byte> v4 = stackalloc byte[4];
            address.TryWriteBytes(v4, out _);
            return IsPublicIpv4(v4);
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal)
            {
                return false;
            }

            Span<byte> b = stackalloc byte[16];
            address.TryWriteBytes(b, out _);

            // Unique local fc00::/7
            if ((b[0] & 0xFE) == 0xFC)
            {
                return false;
            }

            // Unspecified, loopback, and deprecated IPv4-compatible IPv6 (::/96)
            if (b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0
                && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0
                && b[8] == 0 && b[9] == 0 && b[10] == 0 && b[11] == 0)
            {
                return false;
            }

            // IPv4-translated (::ffff:0:0:0/96)
            if (b[0] == 0 && b[1] == 0 && b[2] == 0 && b[3] == 0
                && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0
                && b[8] == 0xFF && b[9] == 0xFF && b[10] == 0 && b[11] == 0)
            {
                return IsPublicIpv4(b.Slice(12, 4));
            }

            // NAT64 local-use prefix (64:ff9b:1::/48)
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && b[4] == 0x00 && b[5] == 0x01)
            {
                return false;
            }

            // NAT64 well-known prefix (64:ff9b::/96) embeds IPv4 in bytes 12..15
            if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B
                && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0
                && b[8] == 0 && b[9] == 0 && b[10] == 0 && b[11] == 0)
            {
                return IsPublicIpv4(b.Slice(12, 4));
            }

            // Documentation (2001:db8::/32)
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8)
            {
                return false;
            }

            // Teredo tunneling (2001:0000::/32)
            if (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00)
            {
                return false;
            }

            // 6to4 tunneling (2002::/16) embeds IPv4 in bytes 2..5
            if (b[0] == 0x20 && b[1] == 0x02)
            {
                return IsPublicIpv4(b.Slice(2, 4));
            }

            // Discard-only (0100::/64)
            if (b[0] == 0x01 && b[1] == 0x00 && b[2] == 0 && b[3] == 0
                && b[4] == 0 && b[5] == 0 && b[6] == 0 && b[7] == 0)
            {
                return false;
            }

            // Multicast (ff00::/8)
            if (b[0] == 0xFF)
            {
                return false;
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Resolves <paramref name="host"/> and verifies that every notation and resolved address is strictly public.
    /// Rejects loopback, localhost names, private/reserved ranges, IPv6 special prefixes, and legacy IPv4 notations resolving non-publicly.
    /// </summary>
    /// <param name="host">Candidate hostname or IP literal (including bracketed IPv6 or legacy numeric IPv4).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Validation result with allowed public addresses when valid.</returns>
    public static async Task<(bool Allowed, IPAddress[] Addresses, string ErrorEn, string ErrorVi)> ResolveAllowedPublicAddressesAsync(
        string? host,
        CancellationToken cancellationToken = default)
    {
        var target = (host ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(target))
        {
            return (false, [], "Address is empty.", "Địa chỉ trống.");
        }

        // Strip enclosing IPv6 brackets such as [::1]
        if (target.StartsWith('[') && target.EndsWith(']'))
        {
            target = target[1..^1].Trim();
        }

        // Strip trailing DNS root dot for checks (e.g. "localhost.")
        var normalized = target.TrimEnd('.');
        if (string.IsNullOrEmpty(normalized))
        {
            return (false, [], "Address is empty.", "Địa chỉ trống.");
        }

        // Block localhost and local-domain names before DNS resolution.
        if (string.Equals(normalized, "localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase)
            || normalized.EndsWith(".local", StringComparison.OrdinalIgnoreCase))
        {
            return (false, [], $"Address '{target}' points to this computer or a local network and is blocked.", $"Địa chỉ '{target}' trỏ tới máy này hoặc mạng nội bộ nên bị chặn.");
        }

        IPAddress[] addresses;
        if (TryParseAnyIpNotation(normalized, out var literal) && literal is not null)
        {
            addresses = [literal];
        }
        else if (!IsValidDomainName(normalized))
        {
            return (false, [], $"'{target}' is not a valid domain name or IP address.", $"'{target}' không phải tên miền hoặc địa chỉ IP hợp lệ.");
        }
        else
        {
            addresses = await Dns.GetHostAddressesAsync(normalized, cancellationToken).ConfigureAwait(false);
        }

        if (addresses.Length == 0 || addresses.Any(ip => !IsProbeAddressAllowed(ip)))
        {
            return (false, [], $"Address '{target}' resolved to a blocked local, private, or reserved network address.", $"Địa chỉ '{target}' trỏ tới địa chỉ nội bộ hoặc dành riêng bị chặn.");
        }

        return (true, addresses, string.Empty, string.Empty);
    }

    /// <summary>Saves outbound email enabled state and clears the password from memory immediately.</summary>
    /// <param name="document">Checklist document.</param>
    /// <param name="enabled">Whether outbound email is saved enabled.</param>
    /// <param name="smtpPassword">Transient password cleared to <c>null</c> right after save.</param>
    public static void SaveOutboundEmail(SetupChecklistDocument document, bool enabled, ref string? smtpPassword)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.OutboundEmailEnabled = enabled;
        document.OutboundEmailExpanded = enabled;
        smtpPassword = null;
    }

    /// <summary>Returns whether a test email send is allowed (requires outbound email saved enabled first).</summary>
    /// <param name="document">Checklist document.</param>
    /// <returns><c>true</c> if outbound email is saved enabled.</returns>
    public static bool CanSendTestEmail(SetupChecklistDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        return document.OutboundEmailEnabled;
    }

    /// <summary>
    /// Performs a real, bounded-timeout reachability check (DNS + probe-address guard + TCP connect).
    /// Never throws and always returns one clear English/Vietnamese sentence.
    /// </summary>
    /// <param name="host">Target hostname or IP address.</param>
    /// <param name="port">Target port (1-65535).</param>
    /// <param name="timeout">Optional timeout (defaults to <see cref="DefaultProbeTimeout"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Reachability outcome and single-sentence EN/VI summary.</returns>
    public static async Task<(bool Reachable, string SummaryEn, string SummaryVi)> CheckReachabilityAsync(
        string? host,
        int port,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var target = (host ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(target) || port is < 1 or > 65535)
        {
            return (false, "Enter a valid address and port (1-65535) before testing reachability.", "Hãy nhập địa chỉ và cổng hợp lệ (1-65535) trước khi kiểm tra kết nối.");
        }

        var limit = timeout is { TotalMilliseconds: > 0 } t ? t : DefaultProbeTimeout;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(limit);

        try
        {
            var resolved = await ResolveAllowedPublicAddressesAsync(target, cts.Token).ConfigureAwait(false);
            if (!resolved.Allowed)
            {
                return (false, resolved.ErrorEn, resolved.ErrorVi);
            }

            using var client = new TcpClient();
            await client.ConnectAsync(resolved.Addresses[0], port, cts.Token).ConfigureAwait(false);
            return (true, $"Reached {target}:{port} successfully.", $"Đã kết nối thành công tới {target}:{port}.");
        }
        catch (OperationCanceledException)
        {
            return (false, $"Connection test to {target}:{port} timed out.", $"Kiểm tra kết nối tới {target}:{port} đã hết thời gian chờ.");
        }
#pragma warning disable CA1031 // Probe failure must never throw or end setup.
        catch (Exception ex) when (ex is SocketException or ArgumentException)
#pragma warning restore CA1031
        {
            return (false, $"Could not reach {target}:{port} ({ex.Message}).", $"Không thể kết nối tới {target}:{port} ({ex.Message}).");
        }
    }

    /// <summary>
    /// Attempts to send a bounded-timeout SMTP test email when outbound email is saved enabled.
    /// Never throws, clears transient password on exit, and returns one clear English/Vietnamese sentence.
    /// </summary>
    /// <param name="document">Checklist document.</param>
    /// <param name="smtpHost">SMTP server hostname.</param>
    /// <param name="smtpPort">SMTP port (1-65535).</param>
    /// <param name="enableSsl">Whether to use TLS/SSL.</param>
    /// <param name="fromAddress">Sender email address.</param>
    /// <param name="toAddress">Recipient email address.</param>
    /// <param name="username">Optional SMTP username.</param>
    /// <param name="password">Optional SMTP password (never persisted).</param>
    /// <param name="timeout">Optional timeout (defaults to <see cref="DefaultProbeTimeout"/>).</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Send outcome and single-sentence EN/VI summary.</returns>
    public static async Task<(bool Sent, string SummaryEn, string SummaryVi)> SendTestEmailAsync(
        SetupChecklistDocument document,
        string? smtpHost,
        int smtpPort,
        bool enableSsl,
        string? fromAddress,
        string? toAddress,
        string? username,
        string? password,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!CanSendTestEmail(document))
        {
            return (false, "Save outbound email enabled before sending a test email.", "Hãy bật và lưu email gửi đi trước khi gửi email thử.");
        }

        var host = (smtpHost ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(host)
            || smtpPort is < 1 or > 65535
            || !MailAddress.TryCreate(fromAddress, out var from)
            || !MailAddress.TryCreate(toAddress, out var to))
        {
            return (false, "Enter a valid SMTP host, port, sender address, and recipient address.", "Hãy nhập server SMTP, cổng, địa chỉ gửi và địa chỉ nhận hợp lệ.");
        }

        var limit = timeout is { TotalMilliseconds: > 0 } t ? t : DefaultProbeTimeout;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(limit);

        try
        {
            var resolved = await ResolveAllowedPublicAddressesAsync(host, cts.Token).ConfigureAwait(false);
            if (!resolved.Allowed)
            {
                return (false, resolved.ErrorEn, resolved.ErrorVi);
            }

            using var message = new MailMessage(from, to)
            {
                Subject = "HNMO setup test email",
                Body = "Your outbound email configuration can send messages.",
            };
            using var smtp = new SmtpClient(host, smtpPort)
            {
                EnableSsl = enableSsl,
                Timeout = (int)Math.Clamp(limit.TotalMilliseconds, 500, 15_000),
            };
            if (!string.IsNullOrWhiteSpace(username))
            {
                smtp.Credentials = new NetworkCredential(username.Trim(), password ?? string.Empty);
            }

            await smtp.SendMailAsync(message, cts.Token).ConfigureAwait(false);
            return (true, $"Test email sent to {to.Address}.", $"Đã gửi email thử tới {to.Address}.");
        }
        catch (OperationCanceledException)
        {
            return (false, "Sending the test email timed out; setup stays open.", "Gửi email thử bị hết thời gian chờ; thiết lập vẫn tiếp tục.");
        }
#pragma warning disable CA1031 // Mail failure must never throw or end setup.
        catch (Exception ex) when (ex is SmtpException or SocketException or InvalidOperationException or FormatException)
#pragma warning restore CA1031
        {
            return (false, $"Test email failed ({ex.Message}); setup stays open.", $"Gửi email thử thất bại ({ex.Message}); thiết lập vẫn tiếp tục.");
        }
    }

    /// <summary>Validates the host's own public Google web client ID (rejects client secrets, whitespace, and brackets).</summary>
    /// <param name="rawClientId">Candidate client ID.</param>
    /// <returns>The <see cref="SetupValidationResult"/>.</returns>
    public static SetupValidationResult ValidateGoogleClientId(string? rawClientId)
    {
        var value = rawClientId ?? string.Empty;
        if (string.IsNullOrEmpty(value))
        {
            return new(
                false,
                null,
                "Google web client ID is required (or skip this step).",
                "Cần nhập Google web client ID (hoặc bỏ qua bước này).");
        }

        if (value.Any(char.IsWhiteSpace)
            || value.IndexOfAny(['<', '>', '[', ']', '{', '}']) >= 0)
        {
            return new(
                false,
                null,
                "Google web client ID cannot contain whitespace or brackets.",
                "Google web client ID không được chứa khoảng trắng hoặc dấu ngoặc.");
        }

        if (value.StartsWith("GOCSPX-", StringComparison.OrdinalIgnoreCase)
            || value.Contains("client_secret", StringComparison.OrdinalIgnoreCase)
            || value.Contains("secret", StringComparison.OrdinalIgnoreCase))
        {
            return new(
                false,
                null,
                "Do not enter a Google client secret; enter the public web client ID only.",
                "Không được nhập client secret; chỉ nhập public web client ID.");
        }

        if (!value.EndsWith(".apps.googleusercontent.com", StringComparison.OrdinalIgnoreCase)
            || value.Length <= ".apps.googleusercontent.com".Length)
        {
            return new(
                false,
                null,
                "Enter a valid Google web client ID ending in '.apps.googleusercontent.com'.",
                "Vui lòng nhập Google web client ID hợp lệ kết thúc bằng '.apps.googleusercontent.com'.");
        }

        return new(true, value, string.Empty, string.Empty);
    }

    /// <summary>Skips player Google sign-in, clearing any client ID and never falling back to the central Hub.</summary>
    /// <param name="document">Checklist document.</param>
    public static void SkipGoogleSignIn(SetupChecklistDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.GoogleClientId = null;
    }

    /// <summary>Marks the wizard completed without force-checking unreviewed steps (especially Safety).</summary>
    /// <param name="document">Checklist document.</param>
    /// <returns><c>true</c> if completed, <c>false</c> if custom server name is still missing.</returns>
    public static bool CompleteWizard(SetupChecklistDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        if (!CanSkipOrFinishServerNameStep(document))
        {
            return false;
        }

        document.CompletedOnce = true;
        document.Dismissed = false;
        return true;
    }

    /// <summary>Dismisses the wizard while remembering the current step so the host can resume anytime.</summary>
    /// <param name="document">Checklist document.</param>
    /// <param name="currentStep">Current step at dismissal.</param>
    public static void DismissWizard(SetupChecklistDocument document, SetupWizardStep currentStep)
    {
        ArgumentNullException.ThrowIfNull(document);
        document.Dismissed = true;
        document.CurrentStep = currentStep;
    }

    private static void CreditStep(SetupChecklistDocument document, SetupWizardStep step)
    {
        var key = step.ToString();
        if (!document.ExplicitlyUncheckedSteps.Contains(key))
        {
            document.CompletedSteps.Add(key);
        }
    }

    private static void SaveChecklistCore(string filePath, SetupChecklistDocument document)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var tempPath = $"{filePath}.{Guid.NewGuid():N}.tmp";
        var json = JsonSerializer.Serialize(document, JsonOptions);
        try
        {
            using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(flushToDisk: true);
            }

            for (var attempt = 1; attempt <= MaxAtomicMoveAttempts; attempt++)
            {
                try
                {
                    File.Move(tempPath, filePath, overwrite: true);
                    return;
                }
                catch (IOException) when (attempt < MaxAtomicMoveAttempts)
                {
                    Thread.Sleep(AtomicMoveRetryDelayMs);
                }
            }
        }
        finally
        {
            if (File.Exists(tempPath))
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch (IOException)
                {
                }
            }
        }
    }

    private static string PreserveDamagedCopy(string filePath)
    {
        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff", System.Globalization.CultureInfo.InvariantCulture);
        var backupPath = $"{filePath}.corrupt-{stamp}.bak";
        File.Copy(filePath, backupPath, overwrite: true);
        return backupPath;
    }

    private static string StripControlAndDirectionChars(string input)
    {
        var sb = new StringBuilder(input.Length);
        foreach (var ch in input)
        {
            if (char.IsControl(ch) || IsInvisibleDirectionChar(ch))
            {
                continue;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    private static bool IsInvisibleDirectionChar(char ch)
        => ch is (>= '\u200B' and <= '\u200F')
            or (>= '\u202A' and <= '\u202E')
            or (>= '\u2066' and <= '\u2069')
            or '\uFEFF';

    private static bool IsPublicIpv4(ReadOnlySpan<byte> b)
    {
        if (b.Length != 4)
        {
            return false;
        }

        // 0.0.0.0/8 (unspecified / this network)
        if (b[0] == 0)
        {
            return false;
        }

        // 10.0.0.0/8 (RFC 1918 private)
        if (b[0] == 10)
        {
            return false;
        }

        // 100.64.0.0/10 (RFC 6598 CGNAT)
        if (b[0] == 100 && b[1] >= 64 && b[1] <= 127)
        {
            return false;
        }

        // 127.0.0.0/8 (loopback)
        if (b[0] == 127)
        {
            return false;
        }

        // 169.254.0.0/16 (link-local)
        if (b[0] == 169 && b[1] == 254)
        {
            return false;
        }

        // 172.16.0.0/12 (RFC 1918 private)
        if (b[0] == 172 && b[1] >= 16 && b[1] <= 31)
        {
            return false;
        }

        // 192.0.0.0/24 (IETF protocol assignments) & 192.0.2.0/24 (TEST-NET-1)
        if (b[0] == 192 && b[1] == 0 && (b[2] == 0 || b[2] == 2))
        {
            return false;
        }

        // 192.168.0.0/16 (RFC 1918 private)
        if (b[0] == 192 && b[1] == 168)
        {
            return false;
        }

        // 198.18.0.0/15 (benchmarking)
        if (b[0] == 198 && (b[1] == 18 || b[1] == 19))
        {
            return false;
        }

        // 198.51.100.0/24 (TEST-NET-2)
        if (b[0] == 198 && b[1] == 51 && b[2] == 100)
        {
            return false;
        }

        // 203.0.113.0/24 (TEST-NET-3)
        if (b[0] == 203 && b[1] == 0 && b[2] == 113)
        {
            return false;
        }

        // 224.0.0.0/4 (multicast) & 240.0.0.0/4 (reserved / broadcast)
        if (b[0] >= 224)
        {
            return false;
        }

        return true;
    }

    private static bool TryParseAnyIpNotation(string value, out IPAddress? address)
    {
        if (IPAddress.TryParse(value, out address))
        {
            return true;
        }

        // Handle legacy IPv4 numeric notations (decimal, hex, octal, shortened a.b, a.b.c).
        var parts = value.Split('.');
        if (parts.Length is < 1 or > 4)
        {
            address = null;
            return false;
        }

        Span<ulong> parsed = stackalloc ulong[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!TryParseIpv4Part(parts[i], out parsed[i]))
            {
                address = null;
                return false;
            }
        }

        uint ipv4;
        switch (parts.Length)
        {
            case 1:
                if (parsed[0] > uint.MaxValue)
                {
                    address = null;
                    return false;
                }

                ipv4 = (uint)parsed[0];
                break;
            case 2:
                if (parsed[0] > 0xFF || parsed[1] > 0xFFFFFF)
                {
                    address = null;
                    return false;
                }

                ipv4 = ((uint)parsed[0] << 24) | (uint)parsed[1];
                break;
            case 3:
                if (parsed[0] > 0xFF || parsed[1] > 0xFF || parsed[2] > 0xFFFF)
                {
                    address = null;
                    return false;
                }

                ipv4 = ((uint)parsed[0] << 24) | ((uint)parsed[1] << 16) | (uint)parsed[2];
                break;
            default:
                if (parsed[0] > 0xFF || parsed[1] > 0xFF || parsed[2] > 0xFF || parsed[3] > 0xFF)
                {
                    address = null;
                    return false;
                }

                ipv4 = ((uint)parsed[0] << 24) | ((uint)parsed[1] << 16) | ((uint)parsed[2] << 8) | (uint)parsed[3];
                break;
        }

        address = new IPAddress([(byte)(ipv4 >> 24), (byte)(ipv4 >> 16), (byte)(ipv4 >> 8), (byte)ipv4]);
        return true;
    }

    private static bool TryParseIpv4Part(string part, out ulong value)
    {
        value = 0;
        if (string.IsNullOrEmpty(part))
        {
            return false;
        }

        if (part.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return part.Length > 2 && ulong.TryParse(part.AsSpan(2), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out value);
        }

        if (part.Length > 1 && part[0] == '0')
        {
            foreach (var ch in part)
            {
                if (ch is < '0' or > '7')
                {
                    return false;
                }

                value = (value * 8) + (ulong)(ch - '0');
                if (value > uint.MaxValue)
                {
                    return false;
                }
            }

            return true;
        }

        return ulong.TryParse(part, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    private static bool IsValidDomainOrIp(string value)
        => TryParseAnyIpNotation(value, out _) || IsValidDomainName(value);

    private static bool IsValidDomainOrIpv4(string value)
        => (IPAddress.TryParse(value, out var ip) && ip.AddressFamily == AddressFamily.InterNetwork)
            || IsValidDomainName(value);

    private static bool IsValidDomainName(string value)
    {
        if (value.Length is 0 or > 253 || value.Any(char.IsWhiteSpace))
        {
            return false;
        }

        if (Uri.CheckHostName(value) != UriHostNameType.Dns)
        {
            return false;
        }

        return value.IndexOfAny(['<', '>', '/', '\\', ':']) < 0;
    }
}
