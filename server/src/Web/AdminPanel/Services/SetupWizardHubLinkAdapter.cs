// <copyright file="SetupWizardHubLinkAdapter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>
/// Concrete <see cref="ISetupWizardHubLinkAdapter"/> backed by <see cref="IHostHubLinkService"/>.
/// </summary>
public sealed class SetupWizardHubLinkAdapter : ISetupWizardHubLinkAdapter
{
    private readonly IHostHubLinkService _hubLinkService;

    /// <summary>Initializes a new instance of the <see cref="SetupWizardHubLinkAdapter"/> class.</summary>
    /// <param name="hubLinkService">The host Hub account link service.</param>
    public SetupWizardHubLinkAdapter(IHostHubLinkService hubLinkService)
    {
        this._hubLinkService = hubLinkService ?? throw new ArgumentNullException(nameof(hubLinkService));
    }

    /// <inheritdoc />
    public async Task<SetupWizardHubLinkStatus> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var status = await this._hubLinkService.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return ToWizardStatus(status);
    }

    /// <inheritdoc />
    public async Task<SetupWizardHubLinkStartResult> StartLinkAsync(CancellationToken cancellationToken = default)
    {
        var start = await this._hubLinkService.StartLinkAsync(cancellationToken).ConfigureAwait(false);
        return new SetupWizardHubLinkStartResult(
            Started: start.Ok,
            SessionId: start.SessionId,
            StartUrl: start.StartUrl,
            RetryAfterSeconds: start.PollIntervalSeconds,
            ErrorEn: start.Error,
            ErrorVi: start.Error);
    }

    /// <inheritdoc />
    public async Task<SetupWizardHubLinkPollResult> PollLinkAsync(string sessionId, CancellationToken cancellationToken = default)
    {
        var poll = await this._hubLinkService.PollLinkAsync(sessionId, cancellationToken).ConfigureAwait(false);
        var isRefused = string.Equals(poll.Status, "refused", StringComparison.OrdinalIgnoreCase);
        return new SetupWizardHubLinkPollResult(
            Status: poll.Status,
            RetryAfterSeconds: poll.RetryAfterSeconds,
            LinkStatus: poll.LinkStatus is { } linked ? ToWizardStatus(linked) : null,
            ErrorEn: isRefused ? "The HNMO Hub link request was refused. Please try again." : poll.Error,
            ErrorVi: isRefused ? "Yêu cầu liên kết HNMO Hub đã bị từ chối. Hãy thử lại." : poll.Error);
    }

    /// <inheritdoc />
    public async Task<SetupWizardHubLinkUnlinkResult> UnlinkAsync(CancellationToken cancellationToken = default)
    {
        var unlink = await this._hubLinkService.UnlinkAsync(cancellationToken).ConfigureAwait(false);
        return new SetupWizardHubLinkUnlinkResult(
            Ok: unlink.Ok,
            ErrorEn: unlink.Error,
            ErrorVi: unlink.Error);
    }

    private static SetupWizardHubLinkStatus ToWizardStatus(HostHubLinkStatus status) => new(
        IsLinked: status.IsLinked,
        MaskedEmail: status.MaskedEmail,
        AccountId: status.AccountId,
        AuthMethods: status.AuthMethods,
        LinkedAtUtc: status.LinkedAtUtc,
        Reason: status.Reason,
        IsServiceWired: true);
}
