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
/// Discovers the host's public IPv4 address using ordered HTTPS endpoints with strict response validation,
/// 4-second per-provider timeout, and 5-minute caching.
/// </summary>
public sealed class PublicIpResolver : IIpAddressResolver
{
    /// <summary>Environment variable overriding the ordered provider URL list.</summary>
    public const string ProviderUrlsEnvironmentVariable = "HNMO_PUBLIC_IP_URLS";

    /// <summary>Ordered default HTTPS lookup endpoints.</summary>
    public static readonly IReadOnlyList<string> DefaultProviderUrls =
    [
        "https://api.ipify.org/?format=text",
        "https://ipv4.icanhazip.com/",
        "https://checkip.amazonaws.com/",
    ];

    private const int MaximumResponseBodyLength = 128;

    private static readonly TimeSpan DefaultProviderTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan DefaultCacheDuration = TimeSpan.FromMinutes(5);
    private static readonly Regex StrictIpv4Regex = new(
        @"(?<![0-9A-Za-z.:])((?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)(?:\.(?:25[0-5]|2[0-4]\d|1\d\d|[1-9]?\d)){3})(?![0-9A-Za-z.:])",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex Ipv6HexPattern = new(
        @"[0-9A-Fa-f]{1,4}:[0-9A-Fa-f]{0,4}:",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly HttpClient SharedHttpClient = new()
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    private readonly SemaphoreSlim lookupGate = new(1, 1);
    private readonly HttpClient httpClient;
    private readonly IReadOnlyList<string> providerUrls;
    private readonly TimeSpan providerTimeout;
    private readonly TimeSpan cacheDuration;
    private readonly TimeProvider timeProvider;
    private readonly ILogger? logger;

    private IPAddress? cachedAddress;
    private DateTimeOffset cachedAtUtc;

    /// <summary>Initializes a new instance of the <see cref="PublicIpResolver"/> class.</summary>
    /// <param name="logger">Optional logger.</param>
    public PublicIpResolver(ILogger? logger = null)
        : this(SharedHttpClient, ResolveProviderUrls(), DefaultProviderTimeout, DefaultCacheDuration, TimeProvider.System, logger)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="PublicIpResolver"/> class for testing.</summary>
    /// <param name="httpClient">HTTP client instance.</param>
    /// <param name="providerUrls">Ordered provider URLs.</param>
    /// <param name="providerTimeout">Per-provider timeout.</param>
    /// <param name="cacheDuration">Cache lifetime.</param>
    /// <param name="timeProvider">Clock provider.</param>
    /// <param name="logger">Optional logger.</param>
    internal PublicIpResolver(
        HttpClient httpClient,
        IReadOnlyList<string> providerUrls,
        TimeSpan providerTimeout,
        TimeSpan cacheDuration,
        TimeProvider timeProvider,
        ILogger? logger = null)
    {
        this.httpClient = httpClient;
        this.providerUrls = providerUrls;
        this.providerTimeout = providerTimeout;
        this.cacheDuration = cacheDuration;
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    /// <summary>
    /// Strictly extracts exactly one IPv4 address from a provider response body, rejecting HTML/XML/JSON,
    /// multi-line responses, IPv6 syntax, and multi-IP payloads.
    /// </summary>
    /// <param name="body">Raw HTTP response body.</param>
    /// <param name="address">Parsed IPv4 address when accepted.</param>
    /// <returns><see langword="true"/> when accepted; otherwise <see langword="false"/>.</returns>
    internal static bool TryParseStrictIPv4(string? body, out IPAddress? address)
    {
        address = null;
        if (string.IsNullOrEmpty(body))
        {
            return false;
        }

        var trimmed = body.Trim();
        if (trimmed.Length == 0 || trimmed.Length > MaximumResponseBodyLength)
        {
            return false;
        }

        if (IPAddress.TryParse(trimmed, out var direct) && direct.AddressFamily == AddressFamily.InterNetwork)
        {
            address = direct;
            return true;
        }

        if (trimmed.IndexOfAny(['<', '>', '{', '}', '[', ']', '\r', '\n']) >= 0
            || trimmed.Contains("<!", StringComparison.Ordinal)
            || trimmed.Contains("::", StringComparison.Ordinal)
            || Ipv6HexPattern.IsMatch(trimmed))
        {
            return false;
        }

        var matches = StrictIpv4Regex.Matches(trimmed);
        if (matches.Count != 1)
        {
            return false;
        }

        if (IPAddress.TryParse(matches[0].Groups[1].Value, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
        {
            address = parsed;
            return true;
        }

        return false;
    }

    /// <summary>Parses <see cref="ProviderUrlsEnvironmentVariable"/> allowing <c>http://</c> or <c>https://</c> entries.</summary>
    /// <param name="rawEnv">Raw environment variable value.</param>
    /// <returns>Override URLs, or <see cref="DefaultProviderUrls"/> when unset/empty.</returns>
    internal static IReadOnlyList<string> ParseProviderUrls(string? rawEnv)
    {
        if (string.IsNullOrWhiteSpace(rawEnv))
        {
            return DefaultProviderUrls;
        }

        var list = new List<string>();
        foreach (var entry in rawEnv.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Uri.TryCreate(entry, UriKind.Absolute, out var uri)
                && (string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(entry);
            }
        }

        return list.Count > 0 ? list : DefaultProviderUrls;
    }

    /// <inheritdoc />
    public async ValueTask<IPAddress> ResolveIPv4Async()
    {
        if (this.TryGetCached(out var cached))
        {
            return cached;
        }

        await this.lookupGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (this.TryGetCached(out cached))
            {
                return cached;
            }

            return await this.QueryProvidersAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            this.lookupGate.Release();
        }
    }

    /// <summary>Bypasses the cache and queries providers fresh.</summary>
    /// <param name="cancellationToken">Caller cancellation token (rethrows without counting as provider failure).</param>
    /// <returns>Newly discovered public IPv4 address.</returns>
    public async Task<IPAddress> ResolveFreshIPv4Async(CancellationToken cancellationToken = default)
    {
        await this.lookupGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await this.QueryProvidersAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            this.lookupGate.Release();
        }
    }

    private static IReadOnlyList<string> ResolveProviderUrls()
        => ParseProviderUrls(Environment.GetEnvironmentVariable(ProviderUrlsEnvironmentVariable));

    private bool TryGetCached(out IPAddress address)
    {
        var existing = this.cachedAddress;
        if (existing is not null && (this.timeProvider.GetUtcNow() - this.cachedAtUtc) < this.cacheDuration)
        {
            address = existing;
            return true;
        }

        address = IPAddress.None;
        return false;
    }

    private async Task<IPAddress> QueryProvidersAsync(CancellationToken cancellationToken)
    {
        List<Exception>? failures = null;

        foreach (var url in this.providerUrls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var timeoutCts = new CancellationTokenSource(this.providerTimeout);
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);

            try
            {
                using var response = await this.httpClient.GetAsync(url, linkedCts.Token).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                var body = await response.Content.ReadAsStringAsync(linkedCts.Token).ConfigureAwait(false);
                if (TryParseStrictIPv4(body, out var parsed) && parsed is not null)
                {
                    this.cachedAddress = parsed;
                    this.cachedAtUtc = this.timeProvider.GetUtcNow();
                    return parsed;
                }

                throw new FormatException($"Provider '{url}' returned an invalid IPv4 body.");
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failures ??= new List<Exception>();
                failures.Add(ex);
                this.logger?.LogDebug(ex, "Public IP provider '{Url}' failed.", url);
            }
        }

        throw new AggregateException("All public IPv4 lookup providers failed.", failures ?? new List<Exception>());
    }
}
