// <copyright file="HostAgreementRecording.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Auth;

using System.IO;
using HNMO.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

/// <summary>
/// The acceptance of the host agreement that comes with a new account: announced right before the account is made, and
/// confirmed right after. Only the confirmed one counts, so an account that couldn't be made leaves no acceptance; and an
/// account whose confirmation got lost in a crash is asked at its first sign-in.
/// </summary>
public sealed class HostAgreementRecording
{
    private readonly IServiceProvider _services;
    private readonly string? _language;
    private readonly string _via;
    private readonly bool _isOpened;
    private readonly DateTimeOffset _acceptedAtUtc;
    private readonly ILogger? _logger;
    private HostAgreementAcceptance? _acceptance;

    /// <summary>Initializes a new instance of the <see cref="HostAgreementRecording"/> class.</summary>
    /// <param name="services">The services, which know the save folder.</param>
    /// <param name="language">The language that was shown.</param>
    /// <param name="via">Where, see <see cref="HostAgreementVia"/>.</param>
    /// <param name="isOpened">Whether the page reported that the text was opened before the tick.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="acceptedAtUtc">When; now, if not given.</param>
    public HostAgreementRecording(IServiceProvider services, string? language, string via, bool isOpened, ILogger? logger, DateTimeOffset? acceptedAtUtc = null)
    {
        this._services = services;
        this._language = language;
        this._via = via;
        this._isOpened = isOpened;
        this._logger = logger;
        this._acceptedAtUtc = acceptedAtUtc ?? DateTimeOffset.UtcNow;
    }

    /// <summary>Announces the acceptance: the account is about to be made.</summary>
    /// <param name="accountName">The login name.</param>
    /// <returns><c>false</c>, if it couldn't be written: then no account may be made.</returns>
    public bool TryAnnounce(string accountName)
    {
        try
        {
            this._acceptance = HostAgreementLog.Append(
                HostAgreementService.SaveDirectoryOf(this._services),
                HostAgreementAcceptance.OfCurrentText(this._language, this._via, accountName, this._acceptedAtUtc, this._isOpened),
                isPending: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger?.LogError(ex, "The acceptance of the host agreement could not be written to the save folder, so no account is made.");
            return false;
        }
    }

    /// <summary>Confirms the acceptance: the account exists now.</summary>
    public void Confirm()
    {
        if (this._acceptance is not { } acceptance)
        {
            return;
        }

        if (this._services.GetService<HostAgreementService>() is { } service)
        {
            service.Save(acceptance);
            return;
        }

        try
        {
            HostAgreementLog.Append(HostAgreementService.SaveDirectoryOf(this._services), acceptance);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            this._logger?.LogError(ex, "The acceptance of the host agreement could not be confirmed in the save folder; the host is asked at the next sign-in.");
        }
    }
}
