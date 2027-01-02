// <copyright file="HostSettingsEndpoints.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.IO;
using System.Net;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Parties;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.Seasons;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Maps administrator-only HTTP endpoints wiring host settings that require no new client message number:
/// Castle Siege skill switch, party voice settings, bots' personal store settings, restart banner, and setup wizard.
/// </summary>
public static class HostSettingsEndpoints
{
    private const string ChecklistFileName = "setup-checklist.json";

    /// <summary>Maps all administrator-only host settings and setup-wizard endpoints.</summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <returns>The endpoint route builder.</returns>
    public static IEndpointRouteBuilder MapHostSettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet(HnmoWebRoutes.HostCastleSiegeSkills, HandleGetSiegeSkills).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPut(HnmoWebRoutes.HostCastleSiegeSkills, HandlePutSiegeSkillsAsync).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapGet(HnmoWebRoutes.HostPartyVoiceSettings, HandleGetPartyVoice).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPut(HnmoWebRoutes.HostPartyVoiceSettings, HandlePutPartyVoice).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapGet(HnmoWebRoutes.HostBotStoreSettings, HandleGetBotStore).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPut(HnmoWebRoutes.HostBotStoreSettings, HandlePutBotStore).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapGet(HnmoWebRoutes.HostRestartBanner, HandleGetRestartBanner).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapGet(HnmoWebRoutes.HostSetupWizard, HandleGetSetupWizard).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPut(HnmoWebRoutes.HostSetupWizard, HandlePutSetupWizard).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostSetupWizardValidate, HandleValidateSetupField).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapGet(HnmoWebRoutes.HostCharacterSlots, HandleGetCharacterSlotsAsync).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostApplyLive, HandleApplyLive).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostPlannedRestart, HandlePlannedRestartAsync).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostPlannedRestartCancel, HandleCancelPlannedRestart).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostSetupWizardHubPoll, HandleHubLinkPollAsync).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostSetupWizardProbe, HandleSetupProbeAsync).RequireAuthorization(AdminPolicies.Administrator);
        endpoints.MapPost(HnmoWebRoutes.HostSetupWizardTestMail, HandleSetupTestMailAsync).RequireAuthorization(AdminPolicies.Administrator);
        return endpoints;
    }

    private static IResult HandleGetSiegeSkills(HttpContext httpContext)
    {
        var gameContext = httpContext.RequestServices.GetService<GameContext>();
        if (gameContext is null)
        {
            return Unavailable("No live game realm is running.", "Chưa có máy chủ game nào đang chạy.");
        }

        return Results.Ok(new
        {
            configuredAllow = CastleSiegeSkillSwitch.GetConfiguredAllowOnOrdinaryMaps(gameContext),
            effectiveAllow = CastleSiegeSkillSwitch.GetEffectiveAllowOnOrdinaryMaps(gameContext),
            isClassic = gameContext.Realm == RealmKind.Classic,
            siegeSkillNumbers = CastleSiegeSkillSwitch.SiegeSkillNumbers.Order().ToArray(),
        });
    }

    private static async Task<IResult> HandlePutSiegeSkillsAsync(HttpContext httpContext, SiegeSkillUpdateRequest request)
    {
        var gameContext = httpContext.RequestServices.GetService<GameContext>();
        if (gameContext is null)
        {
            return Unavailable("No live game realm is running.", "Chưa có máy chủ game nào đang chạy.");
        }

        var effective = await CastleSiegeSkillSwitch.SetAllowOnOrdinaryMapsAsync(gameContext, request.Allow).ConfigureAwait(false);
        return Results.Ok(new
        {
            configuredAllow = CastleSiegeSkillSwitch.GetConfiguredAllowOnOrdinaryMaps(gameContext),
            effectiveAllow = effective,
            isClassic = gameContext.Realm == RealmKind.Classic,
        });
    }

    private static IResult HandleGetPartyVoice(HttpContext httpContext)
    {
        var service = httpContext.RequestServices.GetService<PartyVoiceRelayService>() ?? new PartyVoiceRelayService();
        var settings = service.GetSettings(DateTime.UtcNow);
        return Results.Ok(new
        {
            enabled = settings.Enabled,
            stunUrls = PartyVoiceSettings.SanitizeStunUrls(settings.StunUrls),
        });
    }

    private static IResult HandlePutPartyVoice(HttpContext httpContext, PartyVoiceUpdateRequest request)
    {
        var service = httpContext.RequestServices.GetService<PartyVoiceRelayService>();
        if (service is null)
        {
            return Unavailable("Party voice service is not registered.", "Dịch vụ đàm thoại tổ đội chưa được đăng ký.");
        }

        service.SaveSettings(
            new PartyVoiceSettings
            {
                Enabled = request.Enabled,
                StunUrls = request.StunUrls ?? [],
            },
            DateTime.UtcNow);

        var updated = service.GetSettings(DateTime.UtcNow);
        return Results.Ok(new
        {
            enabled = updated.Enabled,
            stunUrls = PartyVoiceSettings.SanitizeStunUrls(updated.StunUrls),
        });
    }

    private static IResult HandleGetBotStore(HttpContext httpContext)
    {
        var service = httpContext.RequestServices.GetService<BotStoreService>();
        if (service is null)
        {
            return Unavailable("Bot store service is not registered.", "Dịch vụ cửa hàng bot chưa được đăng ký.");
        }

        var cfg = service.Configuration;
        return Results.Ok(new
        {
            enabled = cfg.Enabled,
            normalDailyAccountCap = cfg.NormalDailyAccountCap,
            specialDailyAccountCap = BotStoreConfiguration.SpecialDailyAccountCap,
            specialDailySeasonCap = BotStoreConfiguration.SpecialDailySeasonCap,
            timeZoneId = cfg.TimeZoneId,
        });
    }

    private static IResult HandlePutBotStore(HttpContext httpContext, BotStoreUpdateRequest request)
    {
        var service = httpContext.RequestServices.GetService<BotStoreService>();
        if (service is null)
        {
            return Unavailable("Bot store service is not registered.", "Dịch vụ cửa hàng bot chưa được đăng ký.");
        }

        var cfg = service.Configuration;
        cfg.Enabled = request.Enabled;
        if (request.NormalDailyAccountCap is { } cap)
        {
            cfg.NormalDailyAccountCap = Math.Max(0, cap);
        }

        if (!string.IsNullOrWhiteSpace(request.TimeZoneId))
        {
            cfg.TimeZoneId = request.TimeZoneId.Trim();
        }

        service.SaveConfiguration();

        return Results.Ok(new
        {
            enabled = cfg.Enabled,
            normalDailyAccountCap = cfg.NormalDailyAccountCap,
            specialDailyAccountCap = BotStoreConfiguration.SpecialDailyAccountCap,
            specialDailySeasonCap = BotStoreConfiguration.SpecialDailySeasonCap,
            timeZoneId = cfg.TimeZoneId,
        });
    }

    private static IResult HandleGetRestartBanner(HttpContext httpContext)
    {
        var tracker = httpContext.RequestServices.GetService<HostRestartTracker>();
        if (tracker is null)
        {
            return Unavailable("Restart tracker is not registered.", "Bộ theo dõi khởi động lại chưa được đăng ký.");
        }

        var configuration = httpContext.RequestServices.GetRequiredService<IConfiguration>();
        var realm = httpContext.RequestServices.GetService<AdminPanelRealmContext>();
        var saved = HostRestartTracker.BuildStartupSettingsSnapshot(k => configuration[k], realm?.SeasonKey);
        var dbPasswordChanged = string.Equals(configuration["Database:PasswordChanged"], "true", StringComparison.OrdinalIgnoreCase);
        return Results.Ok(tracker.EvaluateBanner(saved, dbPasswordChanged));
    }

    private static IResult HandleGetSetupWizard(HttpContext httpContext, bool full = false, SetupWizardStep? jumpTo = null)
    {
        var path = ResolveChecklistPath(httpContext.RequestServices);
        var doc = SetupWizardService.LoadChecklist(path, legacyPerSeasonProgress: null, out var corruptBackup);
        var hasCustomName = SetupWizardService.CanSkipOrFinishServerNameStep(doc);
        var hasNonLocalPublicAddress = !string.IsNullOrWhiteSpace(doc.PublicAddress)
            && !string.Equals(doc.PublicAddress, "localhost", StringComparison.OrdinalIgnoreCase)
            && (!IPAddress.TryParse(doc.PublicAddress, out var addr) || !IPAddress.IsLoopback(addr));
        SetupWizardService.ApplyCreditedCompletions(doc, hasCustomName, hasNonLocalPublicAddress, doc.OutboundEmailEnabled);
        var mode = SetupWizardService.ResolveMode(doc.CompletedOnce, full, jumpTo);
        var steps = SetupWizardService.GetSteps(mode);
        return Results.Ok(new
        {
            mode = mode.ToString(),
            steps = steps.Select(s => s.ToString()).ToArray(),
            canFinish = SetupWizardService.CanSkipOrFinishServerNameStep(doc),
            preservedCorruptBackup = corruptBackup,
            checklist = doc,
        });
    }

    private static IResult HandlePutSetupWizard(HttpContext httpContext, SetupWizardUpdateRequest request)
    {
        var path = ResolveChecklistPath(httpContext.RequestServices);
        var doc = SetupWizardService.LoadChecklist(path, legacyPerSeasonProgress: null, out _);

        if (request.SelectedSeasons is { Count: > 0 } selectedSeasons)
        {
            var seasonCheck = SetupWizardService.ValidateSeasons(
                selectedSeasons,
                request.IsHostComputer,
                request.HasSeason9DataPack,
                request.IsHubLinked,
                request.WasGrandfathered);
            if (!seasonCheck.IsValid)
            {
                return Results.BadRequest(new { errorEn = seasonCheck.ErrorEn, errorVi = seasonCheck.ErrorVi });
            }
        }

        if (request.Preset is { } preset && request.PresetSeason is { } presetSeason)
        {
            var mode = SetupWizardService.ResolveMode(doc.CompletedOnce, request.FullMode);
            var decision = SetupWizardService.ApplyPresetSelection(
                doc,
                mode,
                presetSeason,
                preset,
                request.SeasonHasRealCharacters,
                request.RatesAlreadyChanged,
                request.ConfirmedPresetOverwrite);
            if (decision.RequiresConfirmation)
            {
                return Results.Conflict(new
                {
                    requiresConfirmation = true,
                    nextDropdownValue = decision.NextDropdownValue.ToString(),
                });
            }
        }

        if (request.TestEmail && !SetupWizardService.CanSendTestEmail(doc))
        {
            return Results.BadRequest(new
            {
                errorEn = "Save outbound email enabled before sending a test message.",
                errorVi = "Vui lòng bật và lưu email gửi đi trước khi gửi thử.",
            });
        }

        if (request.ServerName is not null)
        {
            var check = SetupWizardService.ValidateServerName(request.ServerName, doc.CustomServerName);
            if (!check.IsValid)
            {
                return Results.BadRequest(new { errorEn = check.ErrorEn, errorVi = check.ErrorVi });
            }

            doc.CustomServerName = check.NormalizedValue;
        }

        if (request.Description is not null)
        {
            var check = SetupWizardService.ValidateDescription(request.Description);
            if (!check.IsValid)
            {
                return Results.BadRequest(new { errorEn = check.ErrorEn, errorVi = check.ErrorVi });
            }

            doc.ServerDescription = check.NormalizedValue;
        }

        if (request.PublicAddress is not null || request.WebPort is not null || request.GameAddress is not null)
        {
            var pub = request.PublicAddress ?? doc.PublicAddress;
            var port = request.WebPort ?? doc.WebPort ?? 8080;
            var game = request.GameAddress ?? doc.GameAddress;
            var check = SetupWizardService.ValidateNetworkEndpoint(pub, port, game);
            if (!check.IsValid)
            {
                return Results.BadRequest(new { errorEn = check.ErrorEn, errorVi = check.ErrorVi });
            }

            doc.PublicAddress = check.NormalizedValue;
            doc.WebPort = port;
            doc.GameAddress = (game ?? string.Empty).Trim();
        }

        if (request.OutboundEmailEnabled is { } emailEnabled)
        {
            var transientPassword = request.SmtpPassword;
            SetupWizardService.SaveOutboundEmail(doc, emailEnabled, ref transientPassword);
        }

        if (request.SkipGoogleSignIn)
        {
            SetupWizardService.SkipGoogleSignIn(doc);
        }
        else if (request.GoogleClientId is not null)
        {
            var check = SetupWizardService.ValidateGoogleClientId(request.GoogleClientId);
            if (!check.IsValid)
            {
                return Results.BadRequest(new { errorEn = check.ErrorEn, errorVi = check.ErrorVi });
            }

            doc.GoogleClientId = check.NormalizedValue;
        }

        if (request.SetStep is { } step && request.SetStepChecked is { } isChecked)
        {
            SetupWizardService.SetStepChecked(doc, step, isChecked);
        }

        if (request.DismissAtStep is { } dismissStep)
        {
            SetupWizardService.DismissWizard(doc, dismissStep);
        }

        if (request.Complete)
        {
            if (!SetupWizardService.CompleteWizard(doc))
            {
                return Results.BadRequest(new
                {
                    errorEn = "A custom server name must be saved before finishing the setup wizard.",
                    errorVi = "Cần lưu tên máy chủ riêng trước khi hoàn tất trình hướng dẫn thiết lập.",
                });
            }
        }

        SetupWizardService.SaveChecklist(path, doc);
        return Results.Ok(new
        {
            canFinish = SetupWizardService.CanSkipOrFinishServerNameStep(doc),
            checklist = doc,
        });
    }

    private static IResult HandleValidateSetupField(SetupWizardValidateRequest request)
    {
        if (request.ProbeIp is not null)
        {
            if (!IPAddress.TryParse(request.ProbeIp, out var ip))
            {
                return Results.BadRequest(new { allowed = false, errorEn = "Invalid IP address.", errorVi = "Địa chỉ IP không hợp lệ." });
            }

            return Results.Ok(new { allowed = SetupWizardService.IsProbeAddressAllowed(ip) });
        }

        if (request.ServerName is not null)
        {
            return Results.Ok(SetupWizardService.ValidateServerName(request.ServerName, request.ExistingSavedName));
        }

        if (request.GoogleClientId is not null)
        {
            return Results.Ok(SetupWizardService.ValidateGoogleClientId(request.GoogleClientId));
        }

        if (request.PublicAddress is not null || request.WebPort is not null)
        {
            return Results.Ok(SetupWizardService.ValidateNetworkEndpoint(request.PublicAddress, request.WebPort ?? 0, request.GameAddress));
        }

        return Results.BadRequest(new { errorEn = "Provide a field to validate.", errorVi = "Vui lòng cung cấp trường cần kiểm tra." });
    }

    private static string ResolveChecklistPath(IServiceProvider services)
    {
        var configuration = services.GetRequiredService<IConfiguration>();
        var configured = configuration["AdminPanel:SetupChecklistPath"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return WebApplicationExtensions.ResolveAdminSavePath(ChecklistFileName, null)
            ?? Path.Combine(AppContext.BaseDirectory, ChecklistFileName);
    }

    private static async Task<IResult> HandleGetCharacterSlotsAsync(HttpContext httpContext, System.Threading.CancellationToken cancellationToken)
    {
        var loader = httpContext.RequestServices.GetService<Func<System.Threading.CancellationToken, Task<IReadOnlyDictionary<Guid, IReadOnlyList<CharacterSlotRecord>>>>>();
        if (loader is null)
        {
            return Unavailable("Character slot loader is not registered.", "Bộ đọc ô nhân vật chưa được đăng ký.");
        }

        var accounts = await loader(cancellationToken).ConfigureAwait(false);
        var reports = new List<object>();
        var totalMoves = 0;
        var totalUnresolved = 0;
        foreach (var (accountId, records) in accounts)
        {
            var plan = CharacterSlotRepair.PlanRepair(records, CharacterSlotRepair.DefaultMaximumCharactersPerAccount);
            totalMoves += plan.Moves.Count;
            totalUnresolved += plan.Unresolved.Count;
            reports.Add(new
            {
                accountId,
                moveCount = plan.Moves.Count,
                unresolvedCount = plan.Unresolved.Count,
                canCreateUniqueConstraint = plan.CanCreateUniqueConstraint,
            });
        }

        return Results.Ok(new
        {
            accountsChecked = accounts.Count,
            totalMoves,
            totalUnresolved,
            canCreateUniqueConstraint = totalUnresolved == 0,
            accounts = reports,
        });
    }

    private static IResult HandleApplyLive(HttpContext httpContext, ApplyLiveRequest request)
    {
        var hook = httpContext.RequestServices.GetService<Func<string, string?, bool>>();
        var result = HostRestartTracker.TryApplyLive(
            request.SettingKey,
            request.Value,
            hook is null ? null : value => hook(request.SettingKey, value));
        return Results.Ok(result);
    }

    private static async Task<IResult> HandlePlannedRestartAsync(HttpContext httpContext, PlannedRestartRequest request)
    {
        var services = httpContext.RequestServices;
        var activityLog = services.GetService<HNMO.GameLogic.ActivityLog.ActivityLogService>();
        var tracker = services.GetService<HostRestartTracker>();
        var lifetime = services.GetService<Microsoft.Extensions.Hosting.IHostApplicationLifetime>();
        var customRestart = services.GetService<Func<ValueTask>>();
        var contexts = services.GetService<IReadOnlyList<GameContext>>()
            ?? (services.GetService<GameContext>() is { } single ? [single] : []);

        var operatorName = httpContext.User.Identity?.Name ?? "admin";
        System.Threading.CancellationTokenSource? restartCts = null;
        if (tracker is not null && !tracker.TryBeginPlannedRestart(out restartCts))
        {
            return Results.Json(
                new
                {
                    messageEn = "A planned restart countdown is already active.",
                    messageVi = "Đang có kế hoạch khởi động lại chờ đếm ngược.",
                },
                statusCode: StatusCodes.Status409Conflict);
        }

        var token = restartCts?.Token ?? System.Threading.CancellationToken.None;
        Task<PlannedRestartResult> RunRestartAsync() => HostRestartTracker.ExecutePlannedRestartSafeAsync(
            request,
            operatorName,
            () => HostRestartTracker.SaveAllPlayersReturningFailuresAsync(contexts),
            (en, vi) => HostRestartTracker.BroadcastNoticeAsync(contexts, en, vi),
            async () =>
            {
                foreach (var ctx in contexts)
                {
                    foreach (var player in await ctx.GetPlayersAsync().ConfigureAwait(false))
                    {
                        await player.DisconnectAsync().ConfigureAwait(false);
                    }
                }
            },
            async () =>
            {
                if (customRestart is not null)
                {
                    await customRestart().ConfigureAwait(false);
                }
                else
                {
                    lifetime?.StopApplication();
                }
            },
            onRestartCompleted: null,
            activityLog,
            delayAsync: null,
            token).AsTask();

        if (request.MinutesUntilRestart is > 0 and var minutes)
        {
            // Return immediately so the web request never hangs for the countdown; notices and cancel continue in the background.
            _ = Task.Run(async () =>
            {
                try
                {
                    await RunRestartAsync().ConfigureAwait(false);
                }
                finally
                {
                    if (tracker is not null && restartCts is not null)
                    {
                        tracker.EndPlannedRestart(restartCts);
                    }
                }
            });

            return Results.Accepted(
                HnmoWebRoutes.HostPlannedRestartCancel,
                new
                {
                    started = true,
                    minutesUntilRestart = minutes,
                    noticeEn = $"Planned restart countdown started ({minutes} min).",
                    noticeVi = $"Đã bắt đầu đếm ngược khởi động lại theo kế hoạch ({minutes} phút).",
                });
        }

        PlannedRestartResult result;
        try
        {
            // Never clear the restart banner when stop is requested; it clears only when the new process starts.
            result = await RunRestartAsync().ConfigureAwait(false);
        }
        finally
        {
            if (tracker is not null && restartCts is not null)
            {
                tracker.EndPlannedRestart(restartCts);
            }
        }

        return result.AbortedForSaveFailure
            ? Results.Json(result, statusCode: StatusCodes.Status409Conflict)
            : Results.Ok(result);
    }

    private static IResult HandleCancelPlannedRestart(HttpContext httpContext)
    {
        var tracker = httpContext.RequestServices.GetService<HostRestartTracker>();
        var cancelled = tracker?.CancelPlannedRestart() == true;
        return Results.Ok(new
        {
            cancelled,
            noticeEn = cancelled ? "Cancellation requested for the active planned restart." : "No planned restart countdown is active.",
            noticeVi = cancelled ? "Đã gửi yêu cầu hủy kế hoạch khởi động lại đang đếm ngược." : "Không có kế hoạch khởi động lại nào đang đếm ngược.",
        });
    }

    private static async Task<IResult> HandleHubLinkPollAsync(HttpContext httpContext, System.Threading.CancellationToken cancellationToken)
    {
        var poller = httpContext.RequestServices.GetService<Func<System.Threading.CancellationToken, Task<HubLinkPollStatus>>>();
        if (poller is null)
        {
            return Unavailable("Hub link poller is not registered.", "Bộ kiểm tra liên kết Hub chưa được đăng ký.");
        }

        var result = await SetupWizardService.PollHubLinkAsync(poller, maxPolls: 10, delay: TimeSpan.FromMilliseconds(250), cancellationToken).ConfigureAwait(false);
        return Results.Ok(result);
    }

    private static async Task<IResult> HandleSetupProbeAsync(SetupProbeRequest request, System.Threading.CancellationToken cancellationToken)
    {
        var (reachable, summaryEn, summaryVi) = await SetupWizardService.CheckReachabilityAsync(
            request.Host,
            request.Port,
            SetupWizardService.DefaultProbeTimeout,
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { reachable, summaryEn, summaryVi });
    }

    private static async Task<IResult> HandleSetupTestMailAsync(HttpContext httpContext, SetupTestMailRequest request, System.Threading.CancellationToken cancellationToken)
    {
        var path = ResolveChecklistPath(httpContext.RequestServices);
        var doc = SetupWizardService.LoadChecklist(path, legacyPerSeasonProgress: null, out _);
        var (sent, summaryEn, summaryVi) = await SetupWizardService.SendTestEmailAsync(
            doc,
            request.SmtpHost,
            request.SmtpPort,
            request.EnableSsl,
            request.FromAddress,
            request.ToAddress,
            request.Username,
            request.Password,
            SetupWizardService.DefaultProbeTimeout,
            cancellationToken).ConfigureAwait(false);
        return Results.Ok(new { sent, summaryEn, summaryVi });
    }

    private static IResult Unavailable(string errorEn, string errorVi)
        => Results.Json(new { ok = false, errorEn, errorVi }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private sealed record SiegeSkillUpdateRequest(bool Allow);

    private sealed record SetupProbeRequest(string? Host, int Port);

    private sealed record SetupTestMailRequest(
        string? SmtpHost,
        int SmtpPort,
        bool EnableSsl,
        string? FromAddress,
        string? ToAddress,
        string? Username,
        string? Password);

    private sealed record ApplyLiveRequest(string SettingKey, string? Value);

    private sealed record PartyVoiceUpdateRequest(bool Enabled, List<string>? StunUrls);

    private sealed record BotStoreUpdateRequest(bool Enabled, int? NormalDailyAccountCap, string? TimeZoneId);

    private sealed record SetupWizardUpdateRequest(
        string? ServerName = null,
        string? Description = null,
        string? PublicAddress = null,
        int? WebPort = null,
        string? GameAddress = null,
        bool? OutboundEmailEnabled = null,
        string? SmtpPassword = null,
        string? GoogleClientId = null,
        bool SkipGoogleSignIn = false,
        SetupWizardStep? SetStep = null,
        bool? SetStepChecked = null,
        SetupWizardStep? DismissAtStep = null,
        bool Complete = false,
        IReadOnlyCollection<SetupSeasonId>? SelectedSeasons = null,
        bool IsHostComputer = true,
        bool HasSeason9DataPack = true,
        bool IsHubLinked = false,
        bool WasGrandfathered = false,
        SetupSeasonId? PresetSeason = null,
        SetupDifficultyPreset? Preset = null,
        bool FullMode = false,
        bool SeasonHasRealCharacters = false,
        bool RatesAlreadyChanged = false,
        bool ConfirmedPresetOverwrite = false,
        bool TestEmail = false);

    private sealed record SetupWizardValidateRequest(
        string? ServerName = null,
        string? ExistingSavedName = null,
        string? PublicAddress = null,
        int? WebPort = null,
        string? GameAddress = null,
        string? GoogleClientId = null,
        string? ProbeIp = null);
}
