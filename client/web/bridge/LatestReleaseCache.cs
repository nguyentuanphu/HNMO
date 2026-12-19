// <copyright file="LatestReleaseCache.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

/// <summary>
/// The website's "Download HNMO" link as the hub's <c>/api/latest</c> gave it, kept for an hour (5 minutes after a
/// failure): each hub call is a paid function call (owner, 2026-11-28), and every visitor's click would make one.
/// </summary>
internal sealed class LatestReleaseCache
{
    /// <summary>How long a link is kept.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromHours(1);

    /// <summary>How long a failure is kept before the hub is asked again.</summary>
    public static readonly TimeSpan AfterFailure = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private string? _link;
    private DateTime _until = DateTime.MinValue;

    /// <summary>Gets the link, asking the hub only when the kept answer is old.</summary>
    /// <param name="fetch">Asks the hub; null when it gave no link.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>The link, or null.</returns>
    public async Task<string?> GetAsync(Func<Task<string?>> fetch, DateTime nowUtc)
    {
        if (nowUtc < this._until)
        {
            return this._link;
        }

        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (nowUtc < this._until)
            {
                return this._link;
            }

            this._link = await fetch().ConfigureAwait(false);
            this._until = nowUtc + (this._link is null ? AfterFailure : Fresh);
            return this._link;
        }
        finally
        {
            this._gate.Release();
        }
    }
}

/// <summary>Public download availability and macOS status reported by the hub.</summary>
internal sealed record HubDownloadStatus(
    bool Client,
    bool Server,
    bool Windows,
    bool Macos,
    bool MacosComingSoon,
    string? MacosMessage,
    string? MacosTag,
    bool Linux,
    bool AutoUpdates,
    string? ClientUrl = null,
    bool ClientMacos = false,
    bool ClientMacosComingSoon = false,
    string? ClientMacosMessage = null,
    string? ClientMacosTag = null,
    string? ClientMacosUrl = null)
{
    /// <summary>Fail-open default used when the hub cannot be reached or is turned off.</summary>
    public static readonly HubDownloadStatus FailOpen = new(
        Client: true,
        Server: true,
        Windows: true,
        Macos: true,
        MacosComingSoon: false,
        MacosMessage: null,
        MacosTag: null,
        Linux: true,
        AutoUpdates: true,
        ClientUrl: null,
        ClientMacos: false,
        ClientMacosComingSoon: false,
        ClientMacosMessage: null,
        ClientMacosTag: null,
        ClientMacosUrl: null);
}

/// <summary>
/// Caches the hub's <c>/api/download-status</c> (and <c>/api/latest</c> client link / macOS status) briefly so player
/// traffic respects the hub call budget and fails open on hub outages.
/// </summary>
internal sealed class HubDownloadStatusCache
{
    /// <summary>How long a successful status check is kept.</summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    /// <summary>How long a fail-open fallback is kept before trying the hub again.</summary>
    public static readonly TimeSpan AfterFailure = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private HubDownloadStatus _status = HubDownloadStatus.FailOpen;
    private DateTime _until = DateTime.MinValue;

    /// <summary>Gets the cached download status, calling <paramref name="fetch"/> only when stale.</summary>
    /// <param name="fetch">Fetches the status and reports whether at least one hub response succeeded.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The cached or freshly resolved <see cref="HubDownloadStatus"/>.</returns>
    public async Task<HubDownloadStatus> GetAsync(Func<Task<(HubDownloadStatus Status, bool Ok)>> fetch, DateTime nowUtc)
    {
        if (nowUtc < this._until)
        {
            return this._status;
        }

        await this._gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (nowUtc < this._until)
            {
                return this._status;
            }

            var (status, ok) = await fetch().ConfigureAwait(false);
            this._status = status;
            this._until = nowUtc + (ok ? Fresh : AfterFailure);
            return this._status;
        }
        finally
        {
            this._gate.Release();
        }
    }
}
