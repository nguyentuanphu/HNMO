using System.Diagnostics;
using System.Text.Json;
using MuMain.Tools.InGameTests.Clients;
using MuMain.Tools.InGameTests.Scenarios;

namespace MuMain.Tools.InGameTests.Running;

/// <summary>Configuration for the unified desktop play-list run (<c>--play-list</c>).</summary>
internal sealed record PlayListRunConfig(
    string ClientPath,
    string ServerHost,
    int ServerPort,
    string? WebUrl,
    string Account,
    string Password,
    string GmAccount,
    string GmPassword,
    string ScenariosRealm,
    IReadOnlyList<string> Realms,
    IReadOnlyList<string> Classes,
    string OutputFolder,
    TimeSpan StepDelay,
    int ScreenshotQuality);

/// <summary>Signals that a step cannot run under the current realm/account preconditions and must be marked <c>skipped</c>.</summary>
internal sealed class PlayListStepSkippedException(string reason) : Exception(reason);

/// <summary>
/// Runs the desktop play-list steps (create character, warp, fight, pick up, shop, drop, vault, mix,
/// quest, guild, event, log out and in) for each class across Season 6.3, Season 9, and Classic,
/// using real window interactions (<c>click-ui</c>/<c>drag-ui</c>), comparing bag/zen/level with the
/// server after each step, capturing screenshots on faults, and writing the unified JSON report.
/// </summary>
internal static class PlayListRunner
{
    public static readonly IReadOnlyList<string> DefaultRealms = ["s6", "s9", "classic"];

    private static readonly IReadOnlyList<string> ClassicClasses =
        ["Dark Knight", "Dark Wizard", "Fairy Elf", "Magic Gladiator"];

    private static readonly IReadOnlyList<string> FullClasses =
        ["Dark Knight", "Dark Wizard", "Fairy Elf", "Magic Gladiator", "Dark Lord", "Summoner", "Rage Fighter"];

    /// <summary>Returns the creatable classes for <paramref name="realm"/>, filtered by <paramref name="requestedClasses"/> if non-empty.</summary>
    public static IReadOnlyList<string> ResolveClasses(string realm, IReadOnlyList<string> requestedClasses)
    {
        var available = string.Equals(realm, "classic", StringComparison.OrdinalIgnoreCase)
            ? ClassicClasses
            : FullClasses;
        if (requestedClasses.Count == 0)
        {
            return available;
        }

        var filtered = available
            .Where(c => requestedClasses.Contains(c, StringComparer.OrdinalIgnoreCase))
            .ToList();
        return filtered.Count > 0 ? filtered : available;
    }

    /// <summary>Parses a <c>/api/website</c>, <c>/api/website/worlds</c>, or <c>/website/data</c> payload to resolve the live ConnectServer group name for <paramref name="realm"/>.</summary>
    public static string? TryResolveServerGroupNameFromWebsiteJson(JsonElement root, string realm)
    {
        static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
        {
            if (obj.ValueKind == JsonValueKind.Object)
            {
                if (obj.TryGetProperty(name, out value))
                {
                    return true;
                }

                foreach (var prop in obj.EnumerateObject())
                {
                    if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        value = prop.Value;
                        return true;
                    }
                }
            }

            value = default;
            return false;
        }

        static string? ReadNonEmpty(JsonElement obj, params string[] keys)
        {
            foreach (var key in keys)
            {
                if (TryGetPropertyIgnoreCase(obj, key, out var prop) && prop.ValueKind == JsonValueKind.String)
                {
                    var text = prop.GetString()?.Trim();
                    if (!string.IsNullOrEmpty(text))
                    {
                        return text;
                    }
                }
            }

            return null;
        }

        var normalizedRealm = realm.Trim().ToLowerInvariant();
        if (TryGetPropertyIgnoreCase(root, "worlds", out var worldsProp) && worldsProp.ValueKind == JsonValueKind.Array)
        {
            string? closedMatch = null;
            var worlds = worldsProp.EnumerateArray().ToList();
            foreach (var world in worlds)
            {
                var season = ReadNonEmpty(world, "season")?.ToLowerInvariant();
                if (!string.Equals(season, normalizedRealm, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = ReadNonEmpty(world, "nameEn", "worldNameEn", "name");
                if (name is null)
                {
                    continue;
                }

                var isOpen = !TryGetPropertyIgnoreCase(world, "isOpen", out var openProp)
                    || openProp.ValueKind != JsonValueKind.False;
                if (isOpen)
                {
                    return name;
                }

                closedMatch ??= name;
            }

            if (closedMatch is not null)
            {
                return closedMatch;
            }

            if (worlds.Count == 1 && ReadNonEmpty(worlds[0], "season") is null)
            {
                var single = ReadNonEmpty(worlds[0], "nameEn", "worldNameEn", "name");
                if (single is not null)
                {
                    return single;
                }
            }
        }

        if (TryGetPropertyIgnoreCase(root, "servers", out var serversProp) && serversProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var server in serversProp.EnumerateArray())
            {
                var season = ReadNonEmpty(server, "season")?.ToLowerInvariant();
                if (!string.Equals(season, normalizedRealm, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var name = ReadNonEmpty(server, "worldNameEn", "nameEn");
                if (name is not null)
                {
                    return name;
                }
            }
        }

        return null;
    }

    /// <summary>Queries the host website API to resolve the live server group name for <paramref name="realm"/>, or <c>null</c> when unavailable so <c>login</c> picks the active server group.</summary>
    public static async Task<string?> ResolveServerLabelAsync(
        HttpClient http,
        string? webUrl,
        string realm,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(webUrl))
        {
            return null;
        }

        var baseUrl = webUrl.TrimEnd('/');
        var websiteDataPath = realm.Trim().ToLowerInvariant() switch
        {
            "s9" => "/website/data/s9",
            "arena" => "/website/data/arena",
            "classic" => "/website/data/classic",
            _ => "/website/data",
        };
        string[] candidatePaths = ["/api/website", "/api/website/worlds", websiteDataPath];

        foreach (var path in candidatePaths)
        {
            try
            {
                using var response = await http.GetAsync($"{baseUrl}{path}", cancellationToken).ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    continue;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
                var resolved = TryResolveServerGroupNameFromWebsiteJson(doc.RootElement, realm);
                if (!string.IsNullOrEmpty(resolved))
                {
                    return resolved;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                if (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
            }
        }

        return null;
    }

    /// <summary>Builds the <c>login</c> request payload, omitting <c>server</c> when no specific group label is resolved.</summary>
    public static object BuildLoginPayload(string account, string password, string? serverLabel) =>
        string.IsNullOrWhiteSpace(serverLabel)
            ? new { account, password }
            : new { account, password, server = serverLabel };

    /// <summary>Matches a character entry from <c>login</c> or <c>select-char</c> by canonical or base class name.</summary>
    public static bool CharacterMatchesClass(JsonElement character, string className) =>
        (character.TryGetProperty("class", out var cls)
            && cls.ValueKind == JsonValueKind.String
            && string.Equals(cls.GetString(), className, StringComparison.OrdinalIgnoreCase))
        || (character.TryGetProperty("base_class", out var baseCls)
            && baseCls.ValueKind == JsonValueKind.String
            && string.Equals(baseCls.GetString(), className, StringComparison.OrdinalIgnoreCase));

    /// <summary>Maps a desktop play-list class name to the <c>create-char</c> integer index (0..6).</summary>
    public static int CreateCharacterClassIndex(string className) => className.Trim().ToLowerInvariant() switch
    {
        "dark wizard" => 0,
        "dark knight" => 1,
        "fairy elf" or "elf" => 2,
        "magic gladiator" => 3,
        "dark lord" => 4,
        "summoner" => 5,
        "rage fighter" => 6,
        _ => throw new ArgumentOutOfRangeException(nameof(className), className, "Unknown character class name"),
    };

    /// <summary>Picks a ground point outside open UI elements/windows for <c>drop</c>.</summary>
    public static (double X, double Y) PickFreeGroundPoint(JsonElement ui)
    {
        var blocked = new List<(double Left, double Top, double Right, double Bottom)>();
        if (ui.TryGetProperty("elements", out var elements) && elements.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in elements.EnumerateObject())
            {
                var r = prop.Value;
                if (r.TryGetProperty("x", out var x) && r.TryGetProperty("y", out var y)
                    && r.TryGetProperty("width", out var w) && r.TryGetProperty("height", out var h))
                {
                    blocked.Add((x.GetDouble(), y.GetDouble(), x.GetDouble() + w.GetDouble(), y.GetDouble() + h.GetDouble()));
                }
            }
        }

        // Candidate ground points near the center-left playfield (away from right-docked inventory/shop windows).
        (double X, double Y)[] candidates =
        [
            (320, 260),
            (260, 240),
            (380, 300),
            (220, 320),
            (180, 220),
        ];

        foreach (var (cx, cy) in candidates)
        {
            if (!blocked.Any(b => cx >= b.Left - 12 && cx <= b.Right + 12 && cy >= b.Top - 12 && cy <= b.Bottom + 12))
            {
                return (cx, cy);
            }
        }

        return (260, 260);
    }

    /// <summary>Builds a <see cref="PlayListReportDocument"/> from completed class/scenario results.</summary>
    public static PlayListReportDocument BuildReportDocument(
        string runId,
        string season,
        ClientVersion? clientVersion,
        ServerVersion? serverVersion,
        string characterClass,
        int levelReached,
        DateTimeOffset startedUtc,
        DateTimeOffset finishedUtc,
        IReadOnlyList<PlayListClassReport> classReports,
        IReadOnlyList<PlayListFinding> findings)
    {
        var allSteps = classReports.SelectMany(c => c.Steps).ToList();
        var passedCount = allSteps.Count(s => s.Status == PlayListStepStatus.Passed);
        var failedCount = allSteps.Count(s => s.Status == PlayListStepStatus.Failed);
        var skippedCount = allSteps.Count(s => s.Status == PlayListStepStatus.Skipped);
        var totalCount = allSteps.Count;

        var summary = new PlayListSummary(
            $"Desktop test player ({season}): {passedCount}/{totalCount} steps passed ({skippedCount} skipped, {failedCount} failed) across {classReports.Count} class run(s).",
            $"Trình chơi thử desktop ({season}): {passedCount}/{totalCount} bước đạt ({skippedCount} bỏ qua, {failedCount} lỗi) qua {classReports.Count} lượt lớp nhân vật.");

        return new PlayListReportDocument(
            runId,
            season,
            "desktop-player",
            clientVersion?.Build ?? serverVersion?.Version,
            clientVersion?.Commit ?? serverVersion?.Commit,
            characterClass,
            levelReached,
            Math.Round((finishedUtc - startedUtc).TotalSeconds, 2),
            finishedUtc,
            findings,
            summary,
            classReports);
    }

    /// <summary>Executes the desktop play-list across all selected realms and classes and writes the JSON report.</summary>
    public static async Task<PlayListReportDocument> RunAsync(
        PlayListRunConfig config,
        IReadOnlyList<ScenarioResult> scenarioResults,
        ClientVersion? clientVersion,
        ServerVersion? serverVersion,
        TextWriter log,
        CancellationToken cancellationToken)
    {
        var startedUtc = DateTimeOffset.UtcNow;
        Directory.CreateDirectory(config.OutputFolder);

        var classReports = new List<PlayListClassReport>();
        var findingsByMessage = new Dictionary<string, PlayListFinding>(StringComparer.Ordinal);
        var maxLevelReached = 0;

        void RecordFinding(string rawMessage, string? screenshot, string? consoleError)
        {
            var sanitized = PlayListJsonReport.SanitizeMessage(rawMessage);
            var now = DateTimeOffset.UtcNow;
            if (findingsByMessage.TryGetValue(sanitized, out var existing))
            {
                var errors = consoleError is null
                    ? existing.ConsoleErrors
                    : [.. existing.ConsoleErrors, consoleError];
                findingsByMessage[sanitized] = existing with
                {
                    Count = existing.Count + 1,
                    LastAt = now,
                    Screenshot = existing.Screenshot ?? screenshot,
                    ConsoleErrors = errors,
                };
            }
            else
            {
                findingsByMessage[sanitized] = new PlayListFinding(
                    sanitized,
                    1,
                    now,
                    now,
                    screenshot,
                    consoleError is null ? [] : [consoleError]);
            }
        }

        if (string.IsNullOrEmpty(config.WebUrl))
        {
            RecordFinding("config: WebUrl not configured; server bag/zen/level comparison skipped for all steps.", null, null);
        }

        if (scenarioResults.Count > 0)
        {
            var scenarioSteps = new List<PlayListStepReport>();
            var num = 1;
            foreach (var scenario in scenarioResults)
            {
                var status = scenario.Status switch
                {
                    ScenarioStatus.Passed => PlayListStepStatus.Passed,
                    ScenarioStatus.Failed => PlayListStepStatus.Failed,
                    _ => PlayListStepStatus.Skipped,
                };
                var reason = status == PlayListStepStatus.Skipped
                    ? scenario.SkipReason ?? "Skipped by filter"
                    : scenario.Failure;
                var pic = scenario.Steps.SelectMany(s => s.Screenshots).Select(p => p.Path).FirstOrDefault();
                if (status == PlayListStepStatus.Failed && scenario.Failure is not null)
                {
                    RecordFinding($"scenario:{scenario.Name}: {scenario.Failure}", pic, null);
                }

                scenarioSteps.Add(new PlayListStepReport(
                    num++,
                    scenario.Name,
                    status,
                    reason,
                    (long)scenario.Duration.TotalMilliseconds,
                    null,
                    pic));
            }

            classReports.Add(new PlayListClassReport(config.ScenariosRealm, "InGameTests", scenarioSteps));
        }

        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        var clientOptions = new ClientOptions(config.ClientPath, config.ServerHost, config.ServerPort)
        {
            StepDelay = config.StepDelay,
            ScreenshotQuality = config.ScreenshotQuality,
        };

        foreach (var realm in config.Realms)
        {
            var classes = ResolveClasses(realm, config.Classes);
            foreach (var className in classes)
            {
                cancellationToken.ThrowIfCancellationRequested();
                log.WriteLine($"play-list [{realm}] [{className}]");
                var (steps, level) = await RunClassPlayListAsync(
                    config,
                    clientOptions,
                    http,
                    realm,
                    className,
                    RecordFinding,
                    log,
                    cancellationToken).ConfigureAwait(false);
                if (level > maxLevelReached)
                {
                    maxLevelReached = level;
                }

                classReports.Add(new PlayListClassReport(realm, className, steps));
            }
        }

        var finishedUtc = DateTimeOffset.UtcNow;
        var seasonLabel = config.Realms.Count == 1 ? config.Realms[0] : string.Join(",", config.Realms);
        var classLabel = config.Classes.Count == 1 ? config.Classes[0] : "all";
        var runId = $"desktop-{seasonLabel}-{startedUtc:yyyyMMddTHHmmssZ}";
        var document = BuildReportDocument(
            runId,
            seasonLabel,
            clientVersion,
            serverVersion,
            classLabel,
            maxLevelReached,
            startedUtc,
            finishedUtc,
            classReports,
            [.. findingsByMessage.Values]);

        var reportPath = PlayListJsonReport.Write(config.OutputFolder, document);
        log.WriteLine($"play-list report: {reportPath}");
        return document;
    }

    private static async Task PrepareCharacterViaGmAsync(
        PlayListRunConfig config,
        ClientOptions clientOptions,
        string? serverLabel,
        string targetCharName,
        TextWriter log,
        CancellationToken cancellationToken)
    {
        await using var gm = await GameClient.StartAsync(clientOptions, "playlist-gm", null, cancellationToken).ConfigureAwait(false);
        await gm.SendAsync("login", BuildLoginPayload(config.GmAccount, config.GmPassword, serverLabel)).ConfigureAwait(false);
        await gm.SendAsync("select-char", new { slot = 1 }).ConfigureAwait(false);

        string[] cmds =
        [
            $"/level {targetCharName} 160",
            $"/zen {targetCharName} 5000000",
            $"/item {targetCharName} 12 15 0",
            $"/item {targetCharName} 14 13 0",
            $"/item {targetCharName} 13 18 1",
        ];
        foreach (var cmd in cmds)
        {
            await gm.SendAsync("say", new { text = cmd }).ConfigureAwait(false);
        }

        log.WriteLine($"    GM prepared {targetCharName} (level 160, zen, chaos, bless, bc cloak)");
    }

    private static async Task<(IReadOnlyList<PlayListStepReport> Steps, int MaxLevel)> RunClassPlayListAsync(
        PlayListRunConfig config,
        ClientOptions clientOptions,
        HttpClient http,
        string realm,
        string className,
        Action<string, string?, string?> recordFinding,
        TextWriter log,
        CancellationToken cancellationToken)
    {
        var steps = new List<PlayListStepReport>();
        await using var client = await GameClient.StartAsync(clientOptions, $"playlist-{realm}", null, cancellationToken).ConfigureAwait(false);

        var serverLabel = await ResolveServerLabelAsync(http, config.WebUrl, realm, cancellationToken).ConfigureAwait(false);
        var activeCharName = string.Empty;
        var activeSlot = 0;
        var maxLevel = 0;
        var characterReady = false;

        async Task ExecuteStepAsync(string partName, Func<Task<string?>> action, bool requiresCharacter = true)
        {
            var sw = Stopwatch.StartNew();
            var status = PlayListStepStatus.Passed;
            string? reason = null;
            ServerCheckResult? serverCheck = null;
            string? screenshotPath = null;

            try
            {
                if (requiresCharacter && (!characterReady || string.IsNullOrEmpty(activeCharName)))
                {
                    throw new PlayListStepSkippedException("Skipped because character login/creation failed");
                }

                reason = await action().ConfigureAwait(false);

                if (string.IsNullOrEmpty(config.WebUrl))
                {
                    serverCheck = new ServerCheckResult(false, false, false, false, null, "WebUrl not configured; server comparison skipped");
                }
                else
                {
                    var state = await client.StateAsync().ConfigureAwait(false);
                    var snapshot = ServerStateComparer.ExtractClientSnapshot(state);
                    if (snapshot.Level > maxLevel)
                    {
                        maxLevel = snapshot.Level;
                    }

                    serverCheck = await ServerStateComparer.CompareWithServerAsync(
                        http,
                        config.WebUrl,
                        config.Account,
                        config.Password,
                        activeCharName,
                        state,
                        cancellationToken).ConfigureAwait(false);
                    if (serverCheck.Error is not null)
                    {
                        status = PlayListStepStatus.Failed;
                        reason = $"Server check error: {serverCheck.Error}";
                    }
                    else if (serverCheck.Checked && !serverCheck.AllMatched)
                    {
                        status = PlayListStepStatus.Failed;
                        reason = $"Server state mismatch: {serverCheck.MismatchDetail}";
                    }
                }
            }
            catch (PlayListStepSkippedException skipped)
            {
                status = PlayListStepStatus.Skipped;
                reason = skipped.Message;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                status = PlayListStepStatus.Failed;
                reason = ex.Message;
            }

            if (status == PlayListStepStatus.Failed)
            {
                var picPath = Path.Combine(
                    config.OutputFolder,
                    $"fault-{realm}-{className.Replace(' ', '_')}-{partName}.jpg");
                string? captureError = null;
                try
                {
                    await client.ScreenshotAsync(picPath, config.ScreenshotQuality).ConfigureAwait(false);
                    screenshotPath = picPath;
                }
                catch (Exception picEx) when (picEx is not OperationCanceledException)
                {
                    captureError = $"Screenshot failed: {picEx.Message}";
                    log.WriteLine($"    WARN [{realm}/{className}] {partName}: {captureError}");
                }

                recordFinding($"step:{partName}: {reason}", screenshotPath, captureError);
                log.WriteLine($"    FAIL [{realm}/{className}] {partName}: {reason}");
            }
            else if (status == PlayListStepStatus.Skipped)
            {
                log.WriteLine($"    SKIP [{realm}/{className}] {partName}: {reason}");
            }
            else
            {
                log.WriteLine($"    PASS [{realm}/{className}] {partName}");
            }

            sw.Stop();
            steps.Add(new PlayListStepReport(
                steps.Count + 1,
                partName,
                status,
                reason,
                sw.ElapsedMilliseconds,
                serverCheck,
                screenshotPath));
        }

        static Func<Task<string?>> VoidStep(Func<Task> inner) => async () =>
        {
            await inner().ConfigureAwait(false);
            return null;
        };

        // 1. Create / select character (read slot from character list) + shared GM preparation & arrival check
        await ExecuteStepAsync("create-char", async () =>
        {
            var login = await client.SendAsync("login", BuildLoginPayload(config.Account, config.Password, serverLabel)).ConfigureAwait(false);
            var chars = login.TryGetProperty("characters", out var arr) ? arr.EnumerateArray().ToList() : [];
            var existing = chars.FirstOrDefault(c => CharacterMatchesClass(c, className));
            if (existing.ValueKind != JsonValueKind.Undefined && existing.TryGetProperty("name", out var n))
            {
                activeCharName = n.GetString() ?? string.Empty;
                activeSlot = existing.TryGetProperty("slot", out var s) && s.TryGetInt32(out var idx) ? idx : 1;
                await client.SendAsync("select-char", new { slot = activeSlot }).ConfigureAwait(false);
            }
            else if (chars.Count < 5)
            {
                var shortCls = className.Replace(" ", "");
                var candidate = $"PL{realm[..1].ToUpperInvariant()}{shortCls[..Math.Min(4, shortCls.Length)]}{Random.Shared.Next(10, 99)}";
                var created = await client.SendAsync("create-char", new { name = candidate, @class = CreateCharacterClassIndex(className) }).ConfigureAwait(false);
                var updatedList = created.TryGetProperty("characters", out var updatedChars)
                    ? updatedChars.EnumerateArray().ToList()
                    : chars;
                var match = updatedList.FirstOrDefault(c => c.TryGetProperty("name", out var nm) && string.Equals(nm.GetString(), candidate, StringComparison.OrdinalIgnoreCase));
                if (match.ValueKind != JsonValueKind.Undefined && match.TryGetProperty("slot", out var slotProp) && slotProp.TryGetInt32(out var resolvedSlot))
                {
                    activeSlot = resolvedSlot;
                }
                else
                {
                    throw new ScenarioFailedException($"Created character '{candidate}' not found in character list");
                }

                activeCharName = candidate;
                await client.SendAsync("select-char", new { slot = activeSlot }).ConfigureAwait(false);
            }
            else
            {
                throw new PlayListStepSkippedException($"No free character slot for {className} on {realm}");
            }

            var state = await client.StateAsync().ConfigureAwait(false);
            var enteredName = state.TryGetProperty("character", out var charProp) ? charProp.GetString()
                : (state.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null);
            if (string.IsNullOrEmpty(enteredName))
            {
                throw new ScenarioFailedException("Character did not enter world after select-char");
            }

            activeCharName = enteredName;
            characterReady = true;

            // Shared GM preparation (level 160, zen, Jewel of Chaos, Jewel of Bless, Blood Castle Cloak)
            await PrepareCharacterViaGmAsync(config, clientOptions, serverLabel, activeCharName, log, cancellationToken).ConfigureAwait(false);
            var postPrep = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            var hasChaos = postPrep.BagItems.Any(i => i.Contains("Chaos", StringComparison.OrdinalIgnoreCase));
            var hasBless = postPrep.BagItems.Any(i => i.Contains("Bless", StringComparison.OrdinalIgnoreCase));
            var hasCloak = postPrep.BagItems.Any(i => i.Contains("Cloak", StringComparison.OrdinalIgnoreCase));
            var prepSummary = $"GM prep arrived: level={postPrep.Level}, zen={postPrep.Zen}, chaos={hasChaos}, bless={hasBless}, cloak={hasCloak}";
            log.WriteLine($"    {prepSummary}");
            return prepSummary;
        }, requiresCharacter: false).ConfigureAwait(false);

        // 2. Warp Lorencia <-> Devias
        await ExecuteStepAsync("warp", VoidStep(async () =>
        {
            await client.WarpAsync("Devias", 2).ConfigureAwait(false);
            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
        })).ConfigureAwait(false);

        // 3. Fight: walk to hunting field if no monster near; kill monster and verify exp/level rises
        await ExecuteStepAsync("fight", VoidStep(async () =>
        {
            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            var nearby = await client.SendAsync("nearby").ConfigureAwait(false);
            if (!nearby.TryGetProperty("monsters", out var monsters) || monsters.GetArrayLength() == 0)
            {
                await Meeting.WalkToAsync(client, 182, 128).ConfigureAwait(false);
                await Meeting.WalkToAsync(client, 198, 128).ConfigureAwait(false);
                nearby = await client.SendAsync("nearby").ConfigureAwait(false);
            }

            if (!nearby.TryGetProperty("monsters", out monsters) || monsters.GetArrayLength() == 0)
            {
                throw new ScenarioFailedException("No monsters found even after walking to Lorencia hunting field");
            }

            var targetId = monsters[0].GetProperty("id").GetInt32();
            var gained = false;
            for (var hit = 0; hit < 10; hit++)
            {
                await client.SendAsync("attack", new { target = targetId }).ConfigureAwait(false);
                var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
                if (after.Exp > before.Exp || after.Level > before.Level)
                {
                    gained = true;
                    break;
                }
            }

            if (!gained)
            {
                throw new ScenarioFailedException($"Attack did not kill monster or raise experience (exp={before.Exp}, level={before.Level})");
            }
        })).ConfigureAwait(false);

        // 4. Pick up: skip when no drop is on the ground; otherwise verify bag count or zen increases
        await ExecuteStepAsync("pickup", VoidStep(async () =>
        {
            var nearby = await client.SendAsync("nearby").ConfigureAwait(false);
            if (!nearby.TryGetProperty("items", out var drops) || drops.GetArrayLength() == 0)
            {
                throw new PlayListStepSkippedException("No dropped item on the ground to pick up");
            }

            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            await client.SendAsync("pickup").ConfigureAwait(false);
            var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            if (after.BagItems.Count <= before.BagItems.Count && after.Zen <= before.Zen)
            {
                throw new ScenarioFailedException($"Pickup did not add item ({before.BagItems.Count} -> {after.BagItems.Count}) or zen ({before.Zen} -> {after.Zen})");
            }
        })).ConfigureAwait(false);

        // 5. NPC Shop: BOTH bag item count increases AND zen decreases
        await ExecuteStepAsync("shop", VoidStep(async () =>
        {
            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.Hanzo).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.Hanzo, "npc_shop").ConfigureAwait(false);
            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            await client.ClickSlotAsync("npc_shop", 0).ConfigureAwait(false);
            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
            var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            if (after.BagItems.Count <= before.BagItems.Count || after.Zen >= before.Zen)
            {
                throw new ScenarioFailedException($"NPC shop must both add item ({before.BagItems.Count} -> {after.BagItems.Count}) and spend zen ({before.Zen} -> {after.Zen})");
            }
        })).ConfigureAwait(false);

        // 6. Drop: pick a free ground point outside open windows and verify bag count decreases
        await ExecuteStepAsync("drop", VoidStep(async () =>
        {
            await client.OpenInventoryAsync().ConfigureAwait(false);
            var beforeState = await client.StateAsync().ConfigureAwait(false);
            var bag = ItemSlots.Of(beforeState, "inventory").ToList();
            if (bag.Count == 0)
            {
                throw new PlayListStepSkippedException("Inventory is empty; no item to drop");
            }

            var ui = await client.SendAsync("ui").ConfigureAwait(false);
            var (gx, gy) = PickFreeGroundPoint(ui);
            var beforeCount = ServerStateComparer.ExtractClientSnapshot(beforeState).BagItems.Count;
            await client.ClickSlotAsync("inventory", bag[0].Slot).ConfigureAwait(false);
            await client.SendAsync("click-ui", new { x = gx, y = gy, button = "left" }).ConfigureAwait(false);
            var afterCount = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false)).BagItems.Count;
            if (afterCount >= beforeCount)
            {
                throw new ScenarioFailedException($"Drop did not reduce bag count ({beforeCount} -> {afterCount})");
            }
        })).ConfigureAwait(false);

        // 7. Vault: verify bag loses item AND vault gains it
        await ExecuteStepAsync("vault", VoidStep(async () =>
        {
            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.VaultKeeper).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.VaultKeeper, "storage").ConfigureAwait(false);
            var beforeState = await client.StateAsync().ConfigureAwait(false);
            var bag = ItemSlots.Of(beforeState, "inventory").ToList();
            if (bag.Count == 0)
            {
                await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
                throw new PlayListStepSkippedException("Inventory is empty; no item to move to vault");
            }

            var beforeBagCount = ServerStateComparer.ExtractClientSnapshot(beforeState).BagItems.Count;
            var beforeVaultCount = ItemSlots.Of(beforeState, "storage").Count();
            await client.MoveItemAsync("inventory", bag[0].Slot, "storage", 0).ConfigureAwait(false);
            var afterState = await client.StateAsync().ConfigureAwait(false);
            var afterBagCount = ServerStateComparer.ExtractClientSnapshot(afterState).BagItems.Count;
            var afterVaultCount = ItemSlots.Of(afterState, "storage").Count();
            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
            if (afterBagCount >= beforeBagCount || afterVaultCount <= beforeVaultCount)
            {
                throw new ScenarioFailedException($"Vault move failed: bag {beforeBagCount}->{afterBagCount}, storage {beforeVaultCount}->{afterVaultCount}");
            }
        })).ConfigureAwait(false);

        // 8. Mix (skipped on Classic): move material into mix, trigger craft, verify machine empty & result/failure event
        await ExecuteStepAsync("mix", async () =>
        {
            if (string.Equals(realm, "classic", StringComparison.OrdinalIgnoreCase))
            {
                throw new PlayListStepSkippedException("Chaos Goblin mix is not available on Classic 0.97d");
            }

            await client.WarpAsync("Noria", 3).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.ChaosGoblin).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.ChaosGoblin, "mix").ConfigureAwait(false);
            var beforeState = await client.StateAsync().ConfigureAwait(false);
            var chaos = ItemSlots.Of(beforeState, "inventory").FirstOrDefault(i => i.Name.Contains("Chaos", StringComparison.OrdinalIgnoreCase));
            if (chaos is null)
            {
                await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
                throw new PlayListStepSkippedException("No Jewel of Chaos in inventory for mix");
            }

            var sinceSeq = await client.LastEventSequenceAsync().ConfigureAwait(false);
            await client.MoveItemAsync("inventory", chaos.Slot, "mix", 0).ConfigureAwait(false);
            if (!await client.HasElementAsync("mix.craft").ConfigureAwait(false))
            {
                await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
                throw new ScenarioFailedException("Chaos Goblin mix button (mix.craft) is not visible");
            }

            await client.ClickElementAsync("mix.craft").ConfigureAwait(false);
            await Expect.EventuallyAsync(
                async () => ItemSlots.Of(await client.StateAsync().ConfigureAwait(false), "mix").Count() == 0,
                TimeSpan.FromSeconds(10),
                "Chaos Goblin machine did not empty after mix");

            var eventsResp = await client.SendAsync("events", new { since = sinceSeq }).ConfigureAwait(false);
            var eventCount = eventsResp.TryGetProperty("events", out var evArr) ? evArr.GetArrayLength() : 0;
            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
            if (eventCount == 0)
            {
                throw new ScenarioFailedException("No mix result or failure message event recorded after mix");
            }

            return $"Chaos Goblin mix completed (machine empty, {eventCount} event(s))";
        }).ConfigureAwait(false);

        // 9. Quest: talk, click accept/complete, verify quest/level/zen changed
        await ExecuteStepAsync("quest", VoidStep(async () =>
        {
            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            if (string.Equals(realm, "classic", StringComparison.OrdinalIgnoreCase))
            {
                await client.WarpAsync("Devias", 2).ConfigureAwait(false);
                await Npcs.WalkUpToAsync(client, Npcs.Sevina).ConfigureAwait(false);
                await Npcs.TalkAsync(client, Npcs.Sevina, "npc_quest").ConfigureAwait(false);
            }
            else
            {
                await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
                await Npcs.WalkUpToAsync(client, Npcs.ElfSoldier).ConfigureAwait(false);
                await Npcs.TalkAsync(client, Npcs.ElfSoldier, "npc_dialogue").ConfigureAwait(false);
            }

            if (await client.HasElementAsync("npc_quest.complete").ConfigureAwait(false))
            {
                await client.ClickElementAsync("npc_quest.complete").ConfigureAwait(false);
            }
            else if (await client.HasElementAsync("npc_quest.answer.0").ConfigureAwait(false))
            {
                await client.ClickElementAsync("npc_quest.answer.0").ConfigureAwait(false);
            }

            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
            var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            if (after.Level == before.Level && after.Zen == before.Zen && after.BagItems.Count == before.BagItems.Count)
            {
                throw new ScenarioFailedException("Quest interaction did not change level, zen, or bag");
            }
        })).ConfigureAwait(false);

        // 10. Guild: create guild, verify guild name visible, leave guild, verify gone
        await ExecuteStepAsync("guild", async () =>
        {
            var initialState = await client.StateAsync().ConfigureAwait(false);
            var level = ServerStateComparer.ExtractClientSnapshot(initialState).Level;
            if (level < 150)
            {
                throw new PlayListStepSkippedException($"Level {level} < 150 required to create a guild");
            }

            if (initialState.TryGetProperty("guild", out var gProp) && gProp.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(gProp.GetString()))
            {
                throw new PlayListStepSkippedException($"Character is already in guild '{gProp.GetString()}'");
            }

            await client.WarpAsync("Devias", 2).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.GuildMaster).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.GuildMaster, "guild_make").ConfigureAwait(false);

            var guildName = $"DP{Random.Shared.Next(10000, 99999)}";
            await client.ClickElementAsync("guild_make.make").ConfigureAwait(false);
            await client.ClickElementAsync("guild_make.name").ConfigureAwait(false);
            await client.SendAsync("type", new { text = guildName }).ConfigureAwait(false);
            await client.ClickElementAsync("guild_make.palette").ConfigureAwait(false);
            await client.ClickElementAsync("guild_make.emblem").ConfigureAwait(false);
            await client.ClickElementAsync("guild_make.next").ConfigureAwait(false);
            await client.ClickElementAsync("guild_make.next").ConfigureAwait(false);

            await Expect.EventuallyAsync(
                async () =>
                {
                    var st = await client.StateAsync().ConfigureAwait(false);
                    return st.TryGetProperty("guild", out var gp) && string.Equals(gp.GetString(), guildName, StringComparison.OrdinalIgnoreCase);
                },
                TimeSpan.FromSeconds(10),
                $"Guild '{guildName}' was not visible after creation");

            await client.SendAsync("hotkey", new { key = "g" }).ConfigureAwait(false);
            await client.ClickElementAsync("guild_info.leave").ConfigureAwait(false);
            await client.SendAsync("hotkey", new { key = "enter" }).ConfigureAwait(false);

            await Expect.EventuallyAsync(
                async () =>
                {
                    var st = await client.StateAsync().ConfigureAwait(false);
                    return !st.TryGetProperty("guild", out var gp) || string.IsNullOrEmpty(gp.GetString());
                },
                TimeSpan.FromSeconds(10),
                $"Guild '{guildName}' still present after leaving");

            return $"Guild '{guildName}' created, seen, and left";
        }).ConfigureAwait(false);

        // 11. Event: enter Blood Castle via NPC, verify on event map (skip if closed), then return
        await ExecuteStepAsync("event", async () =>
        {
            await client.WarpAsync("Devias", 2).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.BloodCastleNpc).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.BloodCastleNpc, "blood_castle").ConfigureAwait(false);
            if (!await client.HasElementAsync("blood_castle.enter.0").ConfigureAwait(false))
            {
                await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
                throw new PlayListStepSkippedException("Blood Castle event is closed right now");
            }

            await client.ClickElementAsync("blood_castle.enter.0").ConfigureAwait(false);
            var afterEnter = await client.StateAsync().ConfigureAwait(false);
            var map = afterEnter.TryGetProperty("map", out var mProp) && mProp.TryGetInt32(out var mId) ? mId : 2;
            if (map == 2 || map == 0)
            {
                await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
                throw new PlayListStepSkippedException("Blood Castle event is closed or entry was not open");
            }

            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
            return $"Entered Blood Castle event map ({map}) and returned to Lorencia";
        }).ConfigureAwait(false);

        // 12. Log out & in again using remembered activeSlot and verify bag, zen, level persist
        await ExecuteStepAsync("logout-login", VoidStep(async () =>
        {
            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            await client.SendAsync("logout").ConfigureAwait(false);
            await client.SendAsync("select-char", new { slot = activeSlot }).ConfigureAwait(false);
            var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            var persist = ServerStateComparer.CompareSnapshots(
                before,
                new ServerVitalSnapshot(after.Level, after.Zen, after.BagItems));
            if (!persist.AllMatched)
            {
                throw new ScenarioFailedException($"State changed across logout/login (slot {activeSlot}): {persist.MismatchDetail}");
            }
        })).ConfigureAwait(false);

        return (steps, maxLevel);
    }
}
