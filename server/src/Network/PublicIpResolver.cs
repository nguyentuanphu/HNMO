// <copyright file="PublicIpResolver.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Extensions.Logging;

/// <summary>
/// Resolves the own ip address by calling an external API to get the public <see cref="IPAddress"/>.
/// </summary>
public class PublicIpResolver : IIpAddressResolver
{
    /// <summary>
    /// Optional environment variable specifying comma- or semicolon-separated public IP lookup URLs.
    /// </summary>
    public const string ProviderUrlsEnvironmentVariable = "HNMO_PUBLIC_IP_URLS";

    /// <summary>
    /// Default ordered external IPv4 discovery endpoints.
    /// </summary>
    public static readonly IReadOnlyList<string> DefaultProviderUrls =
    [
        "https://api.ipify.org/?format=text",
        "https://ipv4.icanhazip.com/",
        "https://checkip.amazonaws.com/",
    ];

    private static readonly TimeSpan ProviderTimeout = TimeSpan.FromSeconds(4);

    private static readonly HttpClient SharedHttpClient = CreateSharedHttpClient();

    private readonly ILogger<PublicIpResolver> _logger;
    private readonly Func<string, CancellationToken, Task<string>> _fetchTextAsync;
    private readonly IReadOnlyList<string>? _configuredProviderUrls;
    private readonly SemaphoreSlim _requestLock = new(1, 1);
    private readonly TimeSpan _maximumCachedAddressLifetime = new(0, 5, 0);
    private IPAddress? _publicIPv4;
    private DateTime _lastRequest = DateTime.MinValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="PublicIpResolver"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    public PublicIpResolver(ILogger<PublicIpResolver> logger)
        : this(logger, null, null)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PublicIpResolver"/> class with custom HTTP transport or providers (for tests).
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="messageHandler">Optional <see cref="HttpMessageHandler"/> for HTTP calls; <c>null</c> uses the shared pooled client.</param>
    /// <param name="providerUrls">Optional ordered provider URLs overriding defaults and <see cref="ProviderUrlsEnvironmentVariable"/>.</param>
    internal PublicIpResolver(
        ILogger<PublicIpResolver> logger,
        HttpMessageHandler? messageHandler,
        IReadOnlyList<string>? providerUrls = null)
    {
        this._logger = logger;
        this._configuredProviderUrls = providerUrls;
        if (messageHandler is null)
        {
            this._fetchTextAsync = FetchWithSharedClientAsync;
        }
        else
        {
            var customClient = new HttpClient(messageHandler, disposeHandler: false);
            this._fetchTextAsync = (url, ct) => customClient.GetStringAsync(url, ct);
        }
    }

    /// <summary>
    /// Gets the public IPv4 address using ordered public IP services.
    /// </summary>
    /// <returns>The public IPv4 address.</returns>
    public async ValueTask<IPAddress> ResolveIPv4Async()
    {
        await this._requestLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this._publicIPv4 is { } cached && this._lastRequest + this._maximumCachedAddressLifetime >= DateTime.UtcNow)
            {
                return cached;
            }

            var resolved = await this.InternalGetIPv4Async(CancellationToken.None).ConfigureAwait(false);
            this._publicIPv4 = resolved;
            this._lastRequest = DateTime.UtcNow;
            return resolved;
        }
        finally
        {
            this._requestLock.Release();
        }
    }

    /// <summary>
    /// Asks the API again, also when the cached address is still young, and keeps the answer for
    /// <see cref="ResolveIPv4Async"/>. A failed request leaves the cached address as it is.
    /// </summary>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>The public IPv4 address.</returns>
    public async ValueTask<IPAddress> ResolveFreshIPv4Async(CancellationToken cancellationToken = default)
    {
        await this._requestLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var address = await this.InternalGetIPv4Async(cancellationToken).ConfigureAwait(false);
            this._publicIPv4 = address;
            this._lastRequest = DateTime.UtcNow;
            return address;
        }
        finally
        {
            this._requestLock.Release();
        }
    }

    /// <summary>Resolves the ordered public IP provider URLs from explicit overrides, environment configuration, or defaults.</summary>
    /// <param name="overrideUrls">Optional explicit provider list.</param>
    /// <returns>The ordered list of HTTP(S) provider URLs.</returns>
    internal static IReadOnlyList<string> ResolveProviderUrls(IReadOnlyList<string>? overrideUrls = null)
    {
        if (overrideUrls is { Count: > 0 })
        {
            return overrideUrls;
        }

        var rawEnv = Environment.GetEnvironmentVariable(ProviderUrlsEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(rawEnv))
        {
            var parsed = rawEnv
                .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
                .ToArray();
            if (parsed.Length > 0)
            {
                return parsed;
            }
        }

        return DefaultProviderUrls;
    }

    /// <summary>Parses an IPv4 literal or plain-text IPv4 body while rejecting HTML or IPv6 responses.</summary>
    /// <param name="response">Raw HTTP response text.</param>
    /// <param name="ipAddress">Outputs the parsed IPv4 address when valid.</param>
    /// <returns><c>true</c> if a valid IPv4 address was parsed; otherwise <c>false</c>.</returns>
    internal static bool TryParseStrictIPv4(string? response, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out IPAddress? ipAddress)
    {
        ipAddress = null;
        if (string.IsNullOrWhiteSpace(response))
        {
            return false;
        }

        var trimmed = response.Trim();
        if (trimmed.Length > 128)
        {
            return false;
        }

        if (IPAddress.TryParse(trimmed, out var direct) && direct.AddressFamily == AddressFamily.InterNetwork)
        {
            ipAddress = direct;
            return true;
        }

        // Reject HTML/XML markup, JSON, multi-line bodies, and IPv6 literals before scanning short plain-text bodies.
        if (trimmed.IndexOfAny(['<', '>', '{', '}', '[', ']', '\r', '\n']) >= 0
            || trimmed.Contains("<!", StringComparison.Ordinal)
            || trimmed.Contains("::", StringComparison.Ordinal)
            || Regex.IsMatch(trimmed, @"(?:^|:)[0-9a-fA-F]{1,4}:[0-9a-fA-F]{1,4}|:[0-9a-fA-F]*\."))
        {
            return false;
        }

        var matches = Regex.Matches(trimmed, @"(?<![\d.])((?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)\.){3}(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?![\d.])");
        if (matches.Count == 1
            && IPAddress.TryParse(matches[0].Value, out var extracted)
            && extracted.AddressFamily == AddressFamily.InterNetwork)
        {
            ipAddress = extracted;
            return true;
        }

        return false;
    }

    private static HttpClient CreateSharedHttpClient()
    {
        var handler = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectTimeout = ProviderTimeout,
        };
        return new HttpClient(handler);
    }

    private static Task<string> FetchWithSharedClientAsync(string url, CancellationToken cancellationToken)
        => SharedHttpClient.GetStringAsync(url, cancellationToken);

    private async ValueTask<IPAddress> InternalGetIPv4Async(CancellationToken cancellationToken)
    {
        var urls = ResolveProviderUrls(this._configuredProviderUrls);
        var errors = new List<Exception>();

        foreach (var url in urls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            this._logger.LogDebug("Start requesting public ip from {url}", url);
            using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            attemptCts.CancelAfter(ProviderTimeout);
            try
            {
                var response = await this._fetchTextAsync(url, attemptCts.Token).ConfigureAwait(false);
                if (TryParseStrictIPv4(response, out var address))
                {
                    this._logger.LogDebug("Request of public ip answered with {ipString} from {url}", address, url);
                    return address;
                }

                this._logger.LogDebug("Request of public ip from {url} answered with unknown format: {response}", url, response);
                errors.Add(new FormatException($"Request of public ip from {url} answered with unknown format: {response}"));
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                this._logger.LogDebug(ex, "Request of public ip from {url} failed.", url);
                errors.Add(ex);
            }
        }

        throw new AggregateException("All public IP lookup services failed.", errors);
    }
}
