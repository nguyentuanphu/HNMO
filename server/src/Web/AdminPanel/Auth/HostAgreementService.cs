// <copyright file="HostAgreementService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Diagnostics;
using System.IO;
using System.Security.Claims;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

/// <summary>
/// The host agreement in the admin panel: whether this server's host accepted the current one, and recording it.
/// The answer is the file all seasons share (<see cref="HostAgreementLog"/>), so one acceptance counts for all of them.
/// Until then an Administrator only gets the agreement page; the game, the players, other staff, the website's API key
/// and the launcher aren't concerned.
/// </summary>
public sealed class HostAgreementService : IDisposable
{
    /// <summary>The address of the agreement page.</summary>
    public const string PagePath = "/host-agreement";

    /// <summary>What stays open to an Administrator who hasn't accepted: signing in and out, the language, the first setup and the launcher.</summary>
    private static readonly string[] OpenPaths =
    [
        PagePath,
        "/login",
        "/create-host-account",
        "/error",
        "/auth",
        "/Culture",
        "/Theme",
        "/_blazor",
        "/_framework",
        "/_content",
        "/css",
        "/js",
        "/img",
        "/fonts",
        "/lib",
        "/api/host-setup",
        "/api/internal",
    ];

    private static readonly string[] RootAssets = [".css", ".js", ".ico", ".png", ".svg", ".webp", ".woff2"];

    private readonly IServiceProvider _services;
    private readonly ILogger<HostAgreementService> _logger;
    private readonly Lock _lock = new();
    private HostAgreementAcceptance? _unsaved;
    private Timer? _saveTimer;
    private long _unreadableSince;

    /// <summary>Initializes a new instance of the <see cref="HostAgreementService"/> class.</summary>
    /// <param name="services">The services.</param>
    /// <param name="logger">The logger.</param>
    public HostAgreementService(IServiceProvider services, ILogger<HostAgreementService> logger)
    {
        this._services = services;
        this._logger = logger;
    }

    /// <summary>Gets or sets how long an unreadable log is waited for before an Administrator is asked again (tests: shorter).</summary>
    internal static TimeSpan ReadPatience { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets the acceptance of the current agreement, or <c>null</c>.</summary>
    public HostAgreementAcceptance? Current => this.TryGetCurrent(out var acceptance) ? acceptance : null;

    /// <summary>
    /// Gets a value indicating whether the acceptance is only kept in memory, because the save folder couldn't be written:
    /// it counts until this program ends and is written as soon as that works.
    /// </summary>
    public bool IsUnsaved => Volatile.Read(ref this._unsaved) is not null;

    /// <summary>Whether a user has to accept the agreement before anything else.</summary>
    /// <param name="user">The user.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>
    /// <c>true</c> for an Administrator who signed in, on a server without an acceptance; never for an API key (the website,
    /// a tool: nobody is there to read it) and never in the public demo.
    /// </returns>
    public async ValueTask<bool> IsRequiredForAsync(ClaimsPrincipal? user, CancellationToken cancellationToken = default)
    {
        if (user?.Identities.Any(identity => identity.IsAuthenticated
                && identity.AuthenticationType != ApiKeyAuthenticationDefaults.AuthenticationScheme
                && identity.HasClaim(identity.RoleClaimType, AdminRoles.Administrator)) is not true
            || this._services.GetService<AdminAuditSettings>() is { IsDemo: true })
        {
            return false;
        }

        while (true)
        {
            if (this.TryGetCurrent(out var acceptance))
            {
                Volatile.Write(ref this._unreadableSince, 0);
                return acceptance is null;
            }

            // The log is held by another program or damaged: that is no "never accepted". Look again for a while, once.
            var now = Stopwatch.GetTimestamp();
            var since = Interlocked.CompareExchange(ref this._unreadableSince, now, 0);
            if (since != 0 && Stopwatch.GetElapsedTime(since, now) >= ReadPatience)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Records an acceptance of the current text by an existing account. If it can't be written, it counts all the same
    /// while this program runs (<see cref="IsUnsaved"/>): a full disk must not lock the host out of the panel.
    /// </summary>
    /// <param name="language">The language that was shown.</param>
    /// <param name="via">Where, see <see cref="HostAgreementVia"/>.</param>
    /// <param name="accountName">The login name.</param>
    /// <param name="isOpened">Whether the text was opened before the tick.</param>
    /// <returns><c>false</c>, if it is only kept in memory for now.</returns>
    public bool Record(string? language, string via, string accountName, bool isOpened)
        => this.Save(HostAgreementAcceptance.OfCurrentText(language, via, accountName, isOpened: isOpened));

    /// <inheritdoc />
    public void Dispose()
    {
        lock (this._lock)
        {
            this._saveTimer?.Dispose();
            this._saveTimer = null;
        }
    }

    /// <summary>Writes an acceptance, or keeps it in memory and tries again every half minute.</summary>
    /// <param name="acceptance">The acceptance.</param>
    /// <returns><c>false</c>, if it is only kept in memory for now.</returns>
    internal bool Save(HostAgreementAcceptance acceptance)
    {
        try
        {
            HostAgreementLog.Append(SaveDirectoryOf(this._services), acceptance);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger.LogError(ex, "The acceptance of the host agreement could not be written to the save folder. It is kept in memory and written as soon as that works.");
            lock (this._lock)
            {
                this._unsaved = acceptance;
                this._saveTimer ??= new Timer(_ => this.TrySaveKept(), null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
            }

            return false;
        }
    }

    /// <summary>Writes the acceptance that is kept in memory.</summary>
    /// <returns>Whether nothing is left to write.</returns>
    internal bool TrySaveKept()
    {
        lock (this._lock)
        {
            if (this._unsaved is not { } acceptance)
            {
                return true;
            }

            try
            {
                HostAgreementLog.Append(SaveDirectoryOf(this._services), acceptance, TimeSpan.FromMilliseconds(200));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }

            this._unsaved = null;
            this._saveTimer?.Dispose();
            this._saveTimer = null;
            this._logger.LogInformation("The acceptance of the host agreement is written to the save folder now.");
            return true;
        }
    }

    /// <summary>Gets the save folder.</summary>
    /// <param name="services">The services, which know it.</param>
    /// <returns>The path.</returns>
    internal static string SaveDirectoryOf(IServiceProvider services) => HostAccountReadyMarker.ResolveSaveDir(services) ?? AppContext.BaseDirectory;

    /// <summary>Gets what the host reads when the acceptance couldn't be written.</summary>
    /// <param name="isVi">Whether in Vietnamese.</param>
    /// <returns>The text.</returns>
    internal static string NotSavedMessage(bool isVi) => isVi
        ? "Chưa lưu được sự đồng ý của bạn vào thư mục save của HNMO, nên chưa có gì thay đổi. Hãy kiểm tra ổ đĩa còn trống và HNMO được phép ghi vào thư mục đó, rồi thử lại."
        : "Your acceptance could not be saved in the save folder of HNMO, so nothing was changed. Check that the disk has free space and that HNMO may write to that folder, then try again.";

    /// <summary>Gets what the host reads as long as the acceptance is only kept in memory.</summary>
    /// <param name="isVi">Whether in Vietnamese.</param>
    /// <returns>The text.</returns>
    internal static string KeptInMemoryMessage(bool isVi) => isVi
        ? "Chưa lưu được sự đồng ý của bạn với bản cam kết vào thư mục save của HNMO. Bạn vẫn dùng trang quản trị bình thường, và HNMO tự thử lưu lại. Hãy kiểm tra ổ đĩa còn trống và HNMO được phép ghi vào thư mục đó. Nếu HNMO khởi động lại trước khi lưu được, bạn sẽ được hỏi lại."
        : "Your acceptance of the host agreement could not be saved in the save folder of HNMO yet. You can use the admin panel as usual, and HNMO tries again by itself. Check that the disk has free space and that HNMO may write to that folder. If HNMO restarts before it is saved, you are asked again.";

    /// <summary>Gets what the host reads when an old page was open.</summary>
    /// <param name="isVi">Whether in Vietnamese.</param>
    /// <returns>The text.</returns>
    internal static string OutdatedMessage(bool isVi) => isVi
        ? "Bản cam kết đã có nội dung mới. Hãy tải lại trang này, đọc nội dung mới rồi đồng ý."
        : "The agreement has a new text. Reload this page, read the new text, then accept it.";

    /// <summary>Keeps everything but the agreement page from an Administrator who hasn't accepted yet.</summary>
    /// <param name="context">The request, with the user of the sign-in cookie.</param>
    /// <param name="next">The rest of the pipeline.</param>
    /// <returns>The task.</returns>
    internal static async Task GuardAsync(HttpContext context, RequestDelegate next)
    {
        if (IsOpen(context.Request)
            || context.RequestServices.GetService<HostAgreementService>() is not { } service
            || !await service.IsRequiredForAsync(context.User, context.RequestAborted).ConfigureAwait(false))
        {
            await next(context).ConfigureAwait(false);
            return;
        }

        context.Response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsGet(context.Request.Method)
            && !context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            var target = (context.Request.Path.Value ?? string.Empty).TrimStart('/') + context.Request.QueryString.Value;
            context.Response.Redirect(context.Request.PathBase + PageAddress(target));
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        var isVi = await LanguageOfAsync(context).ConfigureAwait(false) == HostAgreement.Vietnamese;
        await context.Response.WriteAsJsonAsync(new
        {
            status = "HostAgreementRequired",
            message = isVi
                ? "Hãy mở trang quản trị và đồng ý bản cam kết của chủ máy chủ trước."
                : "Open the admin panel and accept the host agreement first.",
        }).ConfigureAwait(false);
    }

    /// <summary>Gets the address of the agreement page which leads back to another one.</summary>
    /// <param name="returnUrl">The other page, relative to the panel's base address.</param>
    /// <returns>The address.</returns>
    internal static string PageAddress(string returnUrl)
        => returnUrl.Length == 0 ? PagePath : $"{PagePath}?returnUrl={Uri.EscapeDataString(returnUrl)}";

    /// <summary>The language of a request: the guard runs before the step that sets it for the pages.</summary>
    private static async Task<string> LanguageOfAsync(HttpContext context)
    {
        foreach (var provider in context.RequestServices.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value.RequestCultureProviders)
        {
            var asked = await provider.DetermineProviderCultureResult(context).ConfigureAwait(false);
            foreach (var culture in asked?.UICultures ?? [])
            {
                if (HostAgreement.LanguageOf(culture.Value) is { } language)
                {
                    return language;
                }
            }
        }

        return HostAgreement.English;
    }

    private static bool IsOpen(HttpRequest request)
    {
        foreach (var path in OpenPaths)
        {
            if (request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        // A file beside the start page (favicon.ico, HNMO.Web.AdminPanel.styles.css): one segment only, never a log or a download.
        return request.Path.Value is { Length: > 1 } value
            && value.LastIndexOf('/') == 0
            && RootAssets.Any(extension => value.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Looks for the acceptance; <c>false</c>, when the log can't be read whole and nothing else is known.</summary>
    private bool TryGetCurrent(out HostAgreementAcceptance? acceptance)
    {
        // Another hub account linked since: the server has a new owner, who accepts anew.
        var isCertain = HostAgreementLog.TryFindCurrent(SaveDirectoryOf(this._services), a => !HNMO.GameLogic.DeveloperHub.IsHostAgreementOfAnotherAccount(a.Id), out acceptance);
        acceptance ??= Volatile.Read(ref this._unsaved);
        return isCertain || acceptance is not null;
    }
}
