// <copyright file="HostAgreementService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The host agreement in the admin panel: whether this server's host accepted the current one, and recording it.
/// The answer is the file all seasons share (<see cref="HostAgreementLog"/>), so one acceptance counts for all of them.
/// Until then an Administrator only gets the agreement page; the game, the players, other staff, the website's API key
/// and the launcher aren't concerned.
/// </summary>
public sealed class HostAgreementService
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

    /// <summary>Initializes a new instance of the <see cref="HostAgreementService"/> class.</summary>
    /// <param name="services">The services.</param>
    /// <param name="logger">The logger.</param>
    public HostAgreementService(IServiceProvider services, ILogger<HostAgreementService> logger)
    {
        this._services = services;
        this._logger = logger;
    }

    /// <summary>Gets the acceptance of the current agreement, or <c>null</c>.</summary>
    public HostAgreementAcceptance? Current => HostAgreementLog.FindCurrent(SaveDirectoryOf(this._services));

    /// <summary>Whether a user has to accept the agreement before anything else.</summary>
    /// <param name="user">The user.</param>
    /// <returns>
    /// <c>true</c> for an Administrator who signed in, on a server without an acceptance; never for an API key (the website,
    /// a tool: nobody is there to read it) and never in the public demo.
    /// </returns>
    public bool IsRequiredFor(ClaimsPrincipal? user)
        => user?.Identities.Any(identity => identity.IsAuthenticated
                && identity.AuthenticationType != ApiKeyAuthenticationDefaults.AuthenticationScheme
                && identity.HasClaim(identity.RoleClaimType, AdminRoles.Administrator)) is true
            && this._services.GetService<AdminAuditSettings>() is not { IsDemo: true }
            && this.Current is null;

    /// <summary>Records an acceptance of the current text.</summary>
    /// <param name="language">The language that was shown.</param>
    /// <param name="via">Where, see <see cref="HostAgreementVia"/>.</param>
    /// <param name="accountName">The login name.</param>
    /// <returns><c>false</c>, if it couldn't be written: then nothing counts as accepted.</returns>
    public bool TryRecord(string? language, string via, string accountName) => TryRecord(this._services, language, via, accountName, null, this._logger);

    /// <summary>Records an acceptance of the current text.</summary>
    /// <param name="services">The services, which know the save folder.</param>
    /// <param name="language">The language that was shown.</param>
    /// <param name="via">Where, see <see cref="HostAgreementVia"/>.</param>
    /// <param name="accountName">The login name.</param>
    /// <param name="acceptedAtUtc">When; now, if not given.</param>
    /// <param name="logger">The logger.</param>
    /// <returns><c>false</c>, if it couldn't be written.</returns>
    internal static bool TryRecord(IServiceProvider services, string? language, string via, string accountName, DateTimeOffset? acceptedAtUtc, ILogger? logger)
    {
        try
        {
            HostAgreementLog.Append(SaveDirectoryOf(services), HostAgreementAcceptance.OfCurrentText(language, via, accountName, acceptedAtUtc));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogError(ex, "The acceptance of the host agreement could not be written to the save folder.");
            return false;
        }
    }

    /// <summary>Gets what the host reads when the acceptance couldn't be written.</summary>
    /// <param name="isVi">Whether in Vietnamese.</param>
    /// <returns>The text.</returns>
    internal static string NotSavedMessage(bool isVi) => isVi
        ? "Chưa lưu được sự đồng ý của bạn vào thư mục save của HNMO, nên chưa có gì thay đổi. Hãy kiểm tra ổ đĩa còn trống và HNMO được phép ghi vào thư mục đó, rồi thử lại."
        : "Your acceptance could not be saved in the save folder of HNMO, so nothing was changed. Check that the disk has free space and that HNMO may write to that folder, then try again.";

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
    internal static Task GuardAsync(HttpContext context, RequestDelegate next)
    {
        if (IsOpen(context.Request)
            || context.RequestServices.GetService<HostAgreementService>() is not { } service
            || !service.IsRequiredFor(context.User))
        {
            return next(context);
        }

        context.Response.Headers.CacheControl = "no-store";
        if (HttpMethods.IsGet(context.Request.Method)
            && !context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            var target = (context.Request.Path.Value ?? string.Empty).TrimStart('/') + context.Request.QueryString.Value;
            context.Response.Redirect(context.Request.PathBase + PageAddress(target));
            return Task.CompletedTask;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        var isVi = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == HostAgreement.Vietnamese;
        return context.Response.WriteAsJsonAsync(new
        {
            status = "HostAgreementRequired",
            message = isVi
                ? "Hãy mở trang quản trị và đồng ý bản cam kết của chủ máy chủ trước."
                : "Open the admin panel and accept the host agreement first.",
        });
    }

    /// <summary>Gets the address of the agreement page which leads back to another one.</summary>
    /// <param name="returnUrl">The other page, relative to the panel's base address.</param>
    /// <returns>The address.</returns>
    internal static string PageAddress(string returnUrl)
        => returnUrl.Length == 0 ? PagePath : $"{PagePath}?returnUrl={Uri.EscapeDataString(returnUrl)}";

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

    private static string SaveDirectoryOf(IServiceProvider services) => HostAccountReadyMarker.ResolveSaveDir(services) ?? AppContext.BaseDirectory;
}
