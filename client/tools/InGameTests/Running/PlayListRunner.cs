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

    /// <summary>Maps a realm key (<c>s6</c>, <c>s9</c>, <c>classic</c>) to the desktop server selection label.</summary>
    public static string ServerLabelForRealm(string realm) => realm.ToLowerInvariant() switch
    {
        "s9" => "Season 9",
        "classic" => "Classic 0.97d",
        _ => "Season 6.3",
    };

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

            classReports.Add(new PlayListClassReport("s6", "InGameTests", scenarioSteps));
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

        var serverLabel = ServerLabelForRealm(realm);
        var activeCharName = string.Empty;
        var maxLevel = 0;

        async Task ExecuteStepAsync(string partName, Func<Task> action)
        {
            var sw = Stopwatch.StartNew();
            var status = PlayListStepStatus.Passed;
            string? reason = null;
            ServerCheckResult? serverCheck = null;
            string? screenshotPath = null;

            try
            {
                await action().ConfigureAwait(false);
                if (!string.IsNullOrEmpty(config.WebUrl) && !string.IsNullOrEmpty(activeCharName))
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

        // 1. Create / select character and verify name in state
        await ExecuteStepAsync("create-char", async () =>
        {
            var login = await client.SendAsync("login", new { account = config.Account, password = config.Password, server = serverLabel }).ConfigureAwait(false);
            var chars = login.TryGetProperty("characters", out var arr) ? arr.EnumerateArray().ToList() : [];
            var existing = chars.FirstOrDefault(c => c.TryGetProperty("class", out var cls) && string.Equals(cls.GetString(), className, StringComparison.OrdinalIgnoreCase));
            if (existing.ValueKind != JsonValueKind.Undefined && existing.TryGetProperty("name", out var n))
            {
                activeCharName = n.GetString() ?? string.Empty;
                var slot = existing.TryGetProperty("slot", out var s) && s.TryGetInt32(out var idx) ? idx : 1;
                await client.SendAsync("select-char", new { slot }).ConfigureAwait(false);
            }
            else if (chars.Count < 5)
            {
                var shortCls = className.Replace(" ", "");
                var candidate = $"PL{realm[..1].ToUpperInvariant()}{shortCls[..Math.Min(4, shortCls.Length)]}{Random.Shared.Next(10, 99)}";
                await client.SendAsync("create-char", new { name = candidate, @class = className }).ConfigureAwait(false);
                activeCharName = candidate;
                await client.SendAsync("select-char", new { slot = chars.Count + 1 }).ConfigureAwait(false);
            }
            else
            {
                throw new PlayListStepSkippedException($"No free character slot for {className} on {realm}");
            }

            var state = await client.StateAsync().ConfigureAwait(false);
            var enteredName = state.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            if (string.IsNullOrEmpty(enteredName))
            {
                throw new ScenarioFailedException("Character did not enter world after select-char");
            }

            activeCharName = enteredName;
        }).ConfigureAwait(false);

        // 2. Warp Lorencia <-> Devias and verify map changes
        await ExecuteStepAsync("warp", async () =>
        {
            await client.WarpAsync("Devias", 2).ConfigureAwait(false);
            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
        }).ConfigureAwait(false);

        // 3. Fight nearby monster
        await ExecuteStepAsync("fight", async () =>
        {
            var nearby = await client.SendAsync("nearby").ConfigureAwait(false);
            if (!nearby.TryGetProperty("monsters", out var monsters) || monsters.GetArrayLength() == 0)
            {
                throw new PlayListStepSkippedException("No nearby monster found to attack");
            }

            var first = monsters[0];
            var targetId = first.GetProperty("id").GetInt32();
            await client.SendAsync("attack", new { target = targetId }).ConfigureAwait(false);
        }).ConfigureAwait(false);

        // 4. Pick up
        await ExecuteStepAsync("pickup", async () =>
        {
            await client.SendAsync("pickup").ConfigureAwait(false);
        }).ConfigureAwait(false);

        // 5. NPC Shop (real window click-ui) and verify bag count or zen changes
        await ExecuteStepAsync("shop", async () =>
        {
            await client.WarpAsync("Lorencia", 0).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.Hanzo).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.Hanzo, "npc_shop").ConfigureAwait(false);
            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            await client.ClickSlotAsync("npc_shop", 0).ConfigureAwait(false);
            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
            var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            if (after.BagItems.Count <= before.BagItems.Count && after.Zen >= before.Zen)
            {
                throw new ScenarioFailedException($"NPC shop click did not change bag ({before.BagItems.Count} -> {after.BagItems.Count}) or zen ({before.Zen} -> {after.Zen})");
            }
        }).ConfigureAwait(false);

        // 6. Drop (real window click-ui) and verify bag count decreases
        await ExecuteStepAsync("drop", async () =>
        {
            await client.OpenInventoryAsync().ConfigureAwait(false);
            var beforeState = await client.StateAsync().ConfigureAwait(false);
            var bag = ItemSlots.Of(beforeState, "inventory").ToList();
            if (bag.Count == 0)
            {
                throw new PlayListStepSkippedException("Inventory is empty; no item to drop");
            }

            var beforeCount = ServerStateComparer.ExtractClientSnapshot(beforeState).BagItems.Count;
            await client.ClickSlotAsync("inventory", bag[0].Slot).ConfigureAwait(false);
            await client.SendAsync("click-ui", new { x = 120, y = 260, button = "left" }).ConfigureAwait(false);
            var afterCount = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false)).BagItems.Count;
            if (afterCount >= beforeCount)
            {
                throw new ScenarioFailedException($"Drop did not reduce bag count ({beforeCount} -> {afterCount})");
            }
        }).ConfigureAwait(false);

        // 7. Vault (real window click-ui) and verify bag count decreases
        await ExecuteStepAsync("vault", async () =>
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

            var beforeCount = ServerStateComparer.ExtractClientSnapshot(beforeState).BagItems.Count;
            await client.MoveItemAsync("inventory", bag[0].Slot, "storage", 0).ConfigureAwait(false);
            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
            var afterCount = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false)).BagItems.Count;
            if (afterCount >= beforeCount)
            {
                throw new ScenarioFailedException($"Vault move did not reduce bag count ({beforeCount} -> {afterCount})");
            }
        }).ConfigureAwait(false);

        // 8. Mix (skipped on Classic; real window click-ui)
        await ExecuteStepAsync("mix", async () =>
        {
            if (string.Equals(realm, "classic", StringComparison.OrdinalIgnoreCase))
            {
                throw new PlayListStepSkippedException("Chaos Goblin mix is not available on Classic 0.97d");
            }

            await client.WarpAsync("Noria", 3).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.ChaosGoblin).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.ChaosGoblin, "mix").ConfigureAwait(false);
            var windows = await client.OpenWindowsAsync().ConfigureAwait(false);
            if (!windows.Contains("mix"))
            {
                throw new ScenarioFailedException("Chaos Goblin mix window did not open");
            }

            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
        }).ConfigureAwait(false);

        // 9. Quest
        await ExecuteStepAsync("quest", async () =>
        {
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

            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
        }).ConfigureAwait(false);

        // 10. Guild
        await ExecuteStepAsync("guild", async () =>
        {
            await client.WarpAsync("Devias", 2).ConfigureAwait(false);
            await Npcs.WalkUpToAsync(client, Npcs.GuildMaster).ConfigureAwait(false);
            await Npcs.TalkAsync(client, Npcs.GuildMaster, "guild_info").ConfigureAwait(false);
            await client.SendAsync("hotkey", new { key = "escape" }).ConfigureAwait(false);
        }).ConfigureAwait(false);

        // 11. Event readiness
        await ExecuteStepAsync("event", async () =>
        {
            var ui = await client.SendAsync("ui").ConfigureAwait(false);
            if (!ui.TryGetProperty("windows", out _))
            {
                throw new ScenarioFailedException("UI state missing windows array");
            }
        }).ConfigureAwait(false);

        // 12. Log out & in again and verify bag, zen, level persist
        await ExecuteStepAsync("logout-login", async () =>
        {
            var before = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            await client.SendAsync("logout").ConfigureAwait(false);
            await client.SendAsync("select-char", new { slot = 1 }).ConfigureAwait(false);
            var after = ServerStateComparer.ExtractClientSnapshot(await client.StateAsync().ConfigureAwait(false));
            var persist = ServerStateComparer.CompareSnapshots(
                before,
                new ServerVitalSnapshot(after.Level, after.Zen, after.BagItems));
            if (!persist.AllMatched)
            {
                throw new ScenarioFailedException($"State changed across logout/login: {persist.MismatchDetail}");
            }
        }).ConfigureAwait(false);

        return (steps, maxLevel);
    }
}
