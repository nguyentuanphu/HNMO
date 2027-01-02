// <copyright file="CrossHostArenaOptInService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.Interfaces;

/// <summary>
/// Manages Admin Panel opt-in and mandatory 3-point Host Disclaimer consent for the
/// Cross-Host Giao Luu Arena (<c>cross-host-arena</c>), strictly fail-closed on Hub master switch
/// and verified Google account linkage.
/// </summary>
public sealed class CrossHostArenaOptInService
{
    /// <summary>Current version of the 3-point Host Disclaimer.</summary>
    public const string HostDisclaimerVersion = "2026-12-30.v1";

    /// <summary>Canonical Hub feature switch controlling Cross-Host Arena.</summary>
    public const string HubFeatureId = "crossHostArena";

    private static readonly TimeSpan ManualSubmitCooldown = TimeSpan.FromHours(1);
    private static readonly Regex EmailPattern = new(@"[A-Za-z0-9._%+-]+@[A-Za-z0-9.-]+\.[A-Za-z]{2,}", RegexOptions.Compiled);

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
    private readonly Func<string> _hubBaseUrlProvider;
    private readonly HttpClient? _httpClient;
    private readonly object _sync = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="CrossHostArenaOptInService"/> class.
    /// </summary>
    /// <param name="stateFilePath">Optional local state file path; defaults to <c>save/cross-host-arena-opt-in.json</c>.</param>
    /// <param name="hubEnabledProvider">Optional Hub master switch provider (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="googleLinkedProvider">Optional verified Google link provider (defaults to <see cref="DeveloperHub.IsHostLinkedToHub"/>).</param>
    /// <param name="utcNow">Optional UTC clock override for tests.</param>
    /// <param name="hubBaseUrlProvider">Optional Hub base URL provider (defaults to <see cref="DeveloperHub.Url"/>).</param>
    /// <param name="httpClient">Optional HTTP client override for tests.</param>
    public CrossHostArenaOptInService(
        string? stateFilePath = null,
        Func<bool>? hubEnabledProvider = null,
        Func<bool>? googleLinkedProvider = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<string>? hubBaseUrlProvider = null,
        HttpClient? httpClient = null)
    {
        this._stateFilePath = string.IsNullOrWhiteSpace(stateFilePath)
            ? ResolveDefaultPath()
            : stateFilePath;
        this._hubEnabledProvider = hubEnabledProvider ?? (() => HubFeatureGate.Default.IsFeatureAllowed(HubFeatureId));
        this._googleLinkedProvider = googleLinkedProvider ?? (() => DeveloperHub.IsHostLinkedToHub().IsLinked);
        this._utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        this._hubBaseUrlProvider = hubBaseUrlProvider ?? (() => DeveloperHub.Url);
        this._httpClient = httpClient;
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
                ? "Cross-Host Arena hiện chưa được mở cho server này."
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
                FirstPreviewConfirmed = current.FirstPreviewConfirmed,
                LastSentWeekKey = current.LastSentWeekKey,
                LastSentAtUtc = current.LastSentAtUtc,
                SentBySeason = current.SentBySeason is null
                    ? new Dictionary<string, CrossHostSeasonSendRecord>(StringComparer.OrdinalIgnoreCase)
                    : new Dictionary<string, CrossHostSeasonSendRecord>(current.SentBySeason, StringComparer.OrdinalIgnoreCase),
            };

            this.WriteStateUnsafe(next);
        }

        return true;
    }

    /// <summary>Sanitizes a server display name so an account name or email never appears in it.</summary>
    /// <param name="rawServerName">The configured server name.</param>
    /// <param name="accountName">Optional host account name to strip.</param>
    /// <param name="fallbackCode">Fallback server code if empty.</param>
    /// <returns>A safe public server name.</returns>
    public static string SanitizePublicServerName(string? rawServerName, string? accountName = null, string? fallbackCode = null)
    {
        var text = (rawServerName ?? string.Empty).Trim();
        if (!string.IsNullOrWhiteSpace(text))
        {
            text = EmailPattern.Replace(text, string.Empty).Trim();
            if (!string.IsNullOrWhiteSpace(accountName))
            {
                var cleanAccount = accountName.Trim();
                if (cleanAccount.Length >= 2)
                {
                    text = Regex.Replace(text, Regex.Escape(cleanAccount), string.Empty, RegexOptions.IgnoreCase).Trim();
                }
            }
        }

        text = Regex.Replace(text, @"\s{2,}", " ").Trim(' ', '-', '|', '/');
        if (string.IsNullOrWhiteSpace(text))
        {
            var code = (fallbackCode ?? string.Empty).Trim();
            text = string.IsNullOrWhiteSpace(code) ? "HNMO Server" : $"Server {code}";
        }

        return text.Length > 48 ? text[..48] : text;
    }

    /// <summary>Computes the ISO week key (e.g. <c>2027-W01</c>) in <paramref name="timeZone"/> (defaults to <c>Australia/Sydney</c>, DST-aware +10/+11).</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="timeZone">Optional host time zone.</param>
    /// <returns>The week key.</returns>
    public static string GetHostWeekKey(DateTimeOffset utcNow, TimeZoneInfo? timeZone = null)
        => ArenaRanking.WeekKey(utcNow.UtcDateTime, timeZone);

    /// <summary>Computes the ISO week key (e.g. <c>2027-W01</c>) in the real <c>Australia/Sydney</c> time zone (DST-aware +10/+11).</summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>The Sydney week key.</returns>
    public static string GetSydneyWeekKey(DateTimeOffset utcNow)
        => GetHostWeekKey(utcNow, null);

    /// <summary>Builds weekly display-only previews for every running realm that has an <see cref="ArenaPlugIn"/>.</summary>
    /// <param name="servers">Running game servers.</param>
    /// <param name="brandName">Optional host brand display name.</param>
    /// <param name="accountName">Optional host account name/email to strip from <c>serverName</c>.</param>
    /// <returns>One preview per realm that has an arena.</returns>
    public IReadOnlyList<CrossHostWeeklyPreview> BuildWeeklyPreviewsFromServers(
        IDictionary<int, IGameServer>? servers,
        string? brandName = null,
        string? accountName = null)
    {
        if (servers is null || servers.Count == 0)
        {
            return [];
        }

        var realms = new List<CrossHostRealmArenaSource>();
        foreach (var server in servers.Values.OrderBy(s => s.Id))
        {
            if (server is not IGameServerContextProvider provider)
            {
                continue;
            }

            var arena = provider.Context.PlugInManager.GetActivePlugInsOf<ArenaPlugIn>().FirstOrDefault();
            if (arena is null)
            {
                continue;
            }

            var season = ResolveRealmSeason(server.Description, provider.Context);
            realms.Add(new CrossHostRealmArenaSource(server.Id, server.Description, season, arena.Duels.Store, provider.Context.ServerTimeZone));
        }

        return this.BuildWeeklyPreviewsFromRealms(realms, brandName, accountName);
    }

    /// <summary>
    /// Builds weekly display-only previews from running <paramref name="servers"/> (deduped by season)
    /// and falls back to per-season <see cref="HnmoStateStore"/> files on disk when seasons run in separate processes.
    /// </summary>
    /// <param name="servers">Running game servers (may be empty in a shared AdminPanel).</param>
    /// <param name="saveFolder">Optional save folder override for tests.</param>
    /// <param name="brandName">Optional host brand display name.</param>
    /// <param name="accountName">Optional host account name/email to strip from <c>serverName</c>.</param>
    /// <returns>At most one preview per season.</returns>
    public IReadOnlyList<CrossHostWeeklyPreview> BuildWeeklyPreviewsFromEnvironment(
        IDictionary<int, IGameServer>? servers,
        HnmoSaveFolder? saveFolder = null,
        string? brandName = null,
        string? accountName = null)
    {
        var list = new List<CrossHostWeeklyPreview>(this.BuildWeeklyPreviewsFromServers(servers, brandName, accountName));
        var seen = list.Select(p => p.Season).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var effectiveAccount = ResolveAccountFilter(accountName);
        var nowUtc = this._utcNow().UtcDateTime;
        var folder = saveFolder ?? HnmoSaveFolder.Default;

        foreach (var season in new[]
        {
            HnmoSeasonInstance.SeasonSix,
            HnmoSeasonInstance.SeasonNine,
            HnmoSeasonInstance.Arena,
            HnmoSeasonInstance.Classic,
        })
        {
            if (seen.Contains(season))
            {
                continue;
            }

            var statePath = HnmoStateStore.ResolveStateFilePath(HnmoStateStore.StateFileName, folder, season);
            if (string.IsNullOrWhiteSpace(statePath) || !File.Exists(statePath))
            {
                continue;
            }

            var store = ArenaStore.Open(statePath);
            var (weekKey, matches, wins, draws, score) = store.Read(d => ArenaRanking.SummarizeWeek(d, nowUtc));
            if (matches <= 0)
            {
                continue;
            }

            seen.Add(season);
            var rawName = !string.IsNullOrWhiteSpace(brandName)
                ? $"{brandName} ({season.ToUpperInvariant()})"
                : $"HNMO {season.ToUpperInvariant()}";
            list.Add(this.BuildWeeklyPreview(season, rawName, season, matches, wins, draws, score, effectiveAccount, weekKey));
        }

        return list;
    }

    /// <summary>Builds weekly display-only previews from explicit realm <see cref="ArenaStore"/> instances, deduplicated by season.</summary>
    /// <param name="realms">Realm arena sources.</param>
    /// <param name="brandName">Optional host brand display name.</param>
    /// <param name="accountName">Optional host account name/email to strip from <c>serverName</c>.</param>
    /// <returns>One preview per distinct season.</returns>
    public IReadOnlyList<CrossHostWeeklyPreview> BuildWeeklyPreviewsFromRealms(
        IEnumerable<CrossHostRealmArenaSource> realms,
        string? brandName = null,
        string? accountName = null)
    {
        ArgumentNullException.ThrowIfNull(realms);
        var effectiveAccount = ResolveAccountFilter(accountName);
        var nowUtc = this._utcNow().UtcDateTime;
        var seenSeasons = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<CrossHostWeeklyPreview>();
        foreach (var realm in realms)
        {
            var cleanSeason = string.IsNullOrWhiteSpace(realm.Season) ? "s6" : realm.Season.Trim().ToLowerInvariant();
            if (!seenSeasons.Add(cleanSeason))
            {
                continue;
            }

            var (weekKey, matches, wins, draws, score) = realm.Store.Read(d => ArenaRanking.SummarizeWeek(d, nowUtc, realm.TimeZone));
            var rawName = !string.IsNullOrWhiteSpace(brandName) ? $"{brandName} ({cleanSeason.ToUpperInvariant()})" : realm.ServerDescription;
            list.Add(this.BuildWeeklyPreview(cleanSeason, rawName, cleanSeason, matches, wins, draws, score, effectiveAccount, weekKey));
        }

        return list;
    }

    private static string? ResolveAccountFilter(string? explicitAccountName)
    {
        if (!string.IsNullOrWhiteSpace(explicitAccountName))
        {
            return explicitAccountName;
        }

        var link = DeveloperHub.IsHostLinkedToHub();
        return !string.IsNullOrWhiteSpace(link.AccountId) ? link.AccountId : link.MaskedEmail;
    }

    private static string ResolveRealmSeason(string? description, IGameContext context)
    {
        var text = (description ?? string.Empty).ToLowerInvariant();
        if (text.Contains("classic", StringComparison.Ordinal))
        {
            return "classic";
        }

        if (text.Contains("arena", StringComparison.Ordinal))
        {
            return "arena";
        }

        if (text.Contains("season 9", StringComparison.Ordinal) || text.Contains("s9", StringComparison.Ordinal))
        {
            return "s9";
        }

        if (text.Contains("season 6", StringComparison.Ordinal) || text.Contains("s6", StringComparison.Ordinal))
        {
            return "s6";
        }

        var fallback = HnmoSeasonInstance.Current?.Trim().ToLowerInvariant();
        return fallback is "s6" or "s9" or "classic" or "arena" ? fallback : "s6";
    }

    /// <summary>Builds the exact display-only weekly aggregate payload for host preview before sending.</summary>
    /// <param name="serverCode">Short server code.</param>
    /// <param name="rawServerName">Configured server name.</param>
    /// <param name="season">Season label (e.g. <c>s6</c>).</param>
    /// <param name="matches">Weekly matches played.</param>
    /// <param name="wins">Weekly wins.</param>
    /// <param name="draws">Weekly draws.</param>
    /// <param name="score">Weekly score.</param>
    /// <param name="accountName">Optional host account name to exclude from <see cref="CrossHostWeeklyPreview.ServerName"/>.</param>
    /// <param name="weekKeyOverride">Optional week key computed in the same host time zone as the summarized matches.</param>
    /// <returns>The preview object and exact JSON string.</returns>
    public CrossHostWeeklyPreview BuildWeeklyPreview(
        string? serverCode,
        string? rawServerName,
        string? season,
        int matches,
        int wins,
        int draws,
        int score,
        string? accountName = null,
        string? weekKeyOverride = null)
    {
        var cleanCode = string.IsNullOrWhiteSpace(serverCode) ? "main" : serverCode.Trim().ToLowerInvariant();
        if (cleanCode.Length > 24)
        {
            cleanCode = cleanCode[..24];
        }

        var cleanName = SanitizePublicServerName(rawServerName, accountName, cleanCode);
        var cleanSeason = string.IsNullOrWhiteSpace(season) ? "s6" : season.Trim().ToLowerInvariant();
        var weekKey = string.IsNullOrWhiteSpace(weekKeyOverride) ? GetSydneyWeekKey(this._utcNow()) : weekKeyOverride;
        var safeMatches = Math.Max(0, matches);
        var safeWins = Math.Clamp(wins, 0, safeMatches);
        var safeDraws = Math.Clamp(draws, 0, safeMatches - safeWins);
        var safeScore = Math.Max(0, score);

        var obj = new JsonObject
        {
            ["weekKey"] = weekKey,
            ["serverCode"] = cleanCode,
            ["serverName"] = cleanName,
            ["season"] = cleanSeason,
            ["matches"] = safeMatches,
            ["wins"] = safeWins,
            ["draws"] = safeDraws,
            ["score"] = safeScore,
            ["displayOnly"] = true,
            ["noPlayerNames"] = true,
            ["noItemsOrCoins"] = true,
        };

        return new CrossHostWeeklyPreview(
            weekKey,
            cleanCode,
            cleanName,
            cleanSeason,
            safeMatches,
            safeWins,
            safeDraws,
            safeScore,
            obj.ToJsonString(JsonOptions));
    }

    /// <summary>Submits the weekly display-only result to the Hub if opted in, gated, and first-preview confirmed.</summary>
    /// <param name="preview">The exact previewed weekly payload.</param>
    /// <param name="previewConfirmed">Whether the host confirmed the exact first payload on screen.</param>
    /// <param name="isVi">Whether to return Vietnamese status text.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>Submission result.</returns>
    public async Task<CrossHostSubmitResult> SubmitWeeklyResultAsync(
        CrossHostWeeklyPreview preview,
        bool previewConfirmed,
        bool isVi = false,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!this._hubEnabledProvider() || !this._googleLinkedProvider())
        {
            return new CrossHostSubmitResult(false, "gate_off", isVi
                ? "Cross-Host Arena đang tắt hoặc chưa liên kết Google."
                : "Cross-Host Arena is off or Google is not linked.");
        }

        var state = this.LoadState();
        if (!state.OptedIn || !state.DisclaimerAccepted)
        {
            return new CrossHostSubmitResult(false, "not_opted_in", isVi
                ? "Hãy bật tham gia và đồng ý 3 điều khoản trước khi gửi."
                : "Opt in and accept the 3-point disclaimer before sending.");
        }

        if (!state.FirstPreviewConfirmed && !previewConfirmed)
        {
            return new CrossHostSubmitResult(false, "preview_confirmation_required", isVi
                ? "Lần đầu gửi cần xem kỹ dữ liệu bên trên và đánh dấu xác nhận."
                : "Review the exact weekly payload above and confirm before sending the first result.");
        }

        if (preview.Matches <= 0)
        {
            return new CrossHostSubmitResult(false, "no_matches", isVi
                ? "Chưa có trận Đấu trường nào trong tuần này."
                : "No Arena matches played this week yet.");
        }

        var now = this._utcNow();
        var seasonKey = string.IsNullOrWhiteSpace(preview.ServerCode) ? "s6" : preview.ServerCode.Trim().ToLowerInvariant();
        var lastSentForSeason = GetLastSentAtUtcForSeason(state, seasonKey);
        if (lastSentForSeason is { } lastSent && (now - lastSent) < ManualSubmitCooldown)
        {
            return new CrossHostSubmitResult(false, "cooldown", isVi
                ? $"Vui lòng đợi đủ 1 giờ giữa các lần gửi cho {seasonKey.ToUpperInvariant()}."
                : $"Please wait 1 hour between submissions for {seasonKey.ToUpperInvariant()}.");
        }

        var hubUrl = (this._hubBaseUrlProvider() ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(hubUrl))
        {
            return new CrossHostSubmitResult(false, "hub_unconfigured", isVi
                ? "Kết nối Hub đang tắt trên server này."
                : "Hub connection is turned off on this server.");
        }

        try
        {
            using var ownedClient = this._httpClient is null ? new HttpClient() : null;
            var client = this._httpClient ?? ownedClient!;
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{hubUrl}/api/cross-host-arena/weekly")
            {
                Content = new StringContent(preview.PayloadJson, Encoding.UTF8, "application/json"),
            };
            using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return new CrossHostSubmitResult(false, $"http_{(int)response.StatusCode}", isVi
                    ? $"Hub từ chối ({(int)response.StatusCode})."
                    : $"Hub rejected ({(int)response.StatusCode}).");
            }
        }
        catch (HttpRequestException ex)
        {
            return new CrossHostSubmitResult(false, "network_error", ex.Message);
        }

        lock (this._sync)
        {
            var latest = this.LoadStateUnsafe();
            latest.FirstPreviewConfirmed = true;
            latest.SentBySeason ??= new Dictionary<string, CrossHostSeasonSendRecord>(StringComparer.OrdinalIgnoreCase);
            latest.SentBySeason[seasonKey] = new CrossHostSeasonSendRecord(preview.WeekKey, now);
            latest.LastSentWeekKey = $"{seasonKey}:{preview.WeekKey}";
            latest.LastSentAtUtc = now;
            this.WriteStateUnsafe(latest);
        }

        return new CrossHostSubmitResult(true, "sent", isVi
            ? $"Đã gửi (hoặc cập nhật) kết quả tuần {preview.WeekKey} cho {seasonKey.ToUpperInvariant()} lên Hub."
            : $"Sent (or updated) weekly result for {preview.WeekKey} ({seasonKey.ToUpperInvariant()}) on Hub.");
    }

    /// <summary>Fetches the display-only weekly server table from the Hub (0 calls when gate is OFF).</summary>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The current weekly standings rows.</returns>
    public async Task<IReadOnlyList<CrossHostStandingRow>> FetchWeeklyStandingsAsync(CancellationToken cancellationToken = default)
    {
        if (!this._hubEnabledProvider())
        {
            return [];
        }

        var hubUrl = (this._hubBaseUrlProvider() ?? string.Empty).Trim().TrimEnd('/');
        if (string.IsNullOrWhiteSpace(hubUrl))
        {
            return [];
        }

        try
        {
            using var ownedClient = this._httpClient is null ? new HttpClient() : null;
            var client = this._httpClient ?? ownedClient!;
            using var response = await client.GetAsync($"{hubUrl}/api/cross-host-arena", cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return [];
            }

            var node = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken).ConfigureAwait(false);
            if (node?["standings"] is not JsonArray arr)
            {
                return [];
            }

            var list = new List<CrossHostStandingRow>(arr.Count);
            foreach (var item in arr)
            {
                if (item is not JsonObject row)
                {
                    continue;
                }

                list.Add(new CrossHostStandingRow(
                    row["serverName"]?.GetValue<string>() ?? string.Empty,
                    row["serverCode"]?.GetValue<string>() ?? string.Empty,
                    row["season"]?.GetValue<string>() ?? string.Empty,
                    row["weekKey"]?.GetValue<string>() ?? string.Empty,
                    row["matches"]?.GetValue<int>() ?? 0,
                    row["wins"]?.GetValue<int>() ?? 0,
                    row["draws"]?.GetValue<int>() ?? 0,
                    row["score"]?.GetValue<int>() ?? 0));
            }

            return list;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            return [];
        }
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

    private void WriteStateUnsafe(CrossHostOptInState next)
    {
        var directory = Path.GetDirectoryName(this._stateFilePath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var json = JsonSerializer.Serialize(next, JsonOptions);
        File.WriteAllText(this._stateFilePath, json, Encoding.UTF8);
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

        /// <summary>Gets or sets whether the host confirmed the exact first weekly payload preview.</summary>
        [JsonPropertyName("firstPreviewConfirmed")]
        public bool FirstPreviewConfirmed { get; set; }

        /// <summary>Gets or sets the last submitted Sydney week key (legacy single-value fallback).</summary>
        [JsonPropertyName("lastSentWeekKey")]
        public string? LastSentWeekKey { get; set; }

        /// <summary>Gets or sets the UTC timestamp of the last weekly submission (legacy single-value fallback).</summary>
        [JsonPropertyName("lastSentAtUtc")]
        public DateTimeOffset? LastSentAtUtc { get; set; }

        /// <summary>Gets or sets per-season last submitted week key and UTC timestamp.</summary>
        [JsonPropertyName("sentBySeason")]
        public Dictionary<string, CrossHostSeasonSendRecord>? SentBySeason { get; set; }
    }

    /// <summary>Per-season record of the most recent weekly submission.</summary>
    public sealed record CrossHostSeasonSendRecord(
        [property: JsonPropertyName("weekKey")] string WeekKey,
        [property: JsonPropertyName("sentAtUtc")] DateTimeOffset SentAtUtc);

    private static DateTimeOffset? GetLastSentAtUtcForSeason(CrossHostOptInState state, string seasonKey)
    {
        if (state.SentBySeason is not null && state.SentBySeason.TryGetValue(seasonKey, out var record))
        {
            return record.SentAtUtc;
        }

        if (state.LastSentAtUtc is { } legacyAt && !string.IsNullOrWhiteSpace(state.LastSentWeekKey))
        {
            var colonIdx = state.LastSentWeekKey.IndexOf(':', StringComparison.Ordinal);
            if (colonIdx > 0)
            {
                var legacySeason = state.LastSentWeekKey[..colonIdx];
                if (string.Equals(legacySeason, seasonKey, StringComparison.OrdinalIgnoreCase))
                {
                    return legacyAt;
                }
            }
        }

        return null;
    }

    /// <summary>Exact weekly display-only payload previewed before sending.</summary>
    public sealed record CrossHostWeeklyPreview(
        string WeekKey,
        string ServerCode,
        string ServerName,
        string Season,
        int Matches,
        int Wins,
        int Draws,
        int Score,
        string PayloadJson);

    /// <summary>Result of a weekly Cross-Host Arena submission.</summary>
    public sealed record CrossHostSubmitResult(bool Ok, string Code, string Message);

    /// <summary>One running realm's Arena store source.</summary>
    public sealed record CrossHostRealmArenaSource(
        int ServerId,
        string ServerDescription,
        string Season,
        ArenaStore Store,
        TimeZoneInfo? TimeZone = null);

    /// <summary>One row in the public Hub Cross-Host Arena weekly standings table.</summary>
    public sealed record CrossHostStandingRow(
        string ServerName,
        string ServerCode,
        string Season,
        string WeekKey,
        int Matches,
        int Wins,
        int Draws,
        int Score);
}
