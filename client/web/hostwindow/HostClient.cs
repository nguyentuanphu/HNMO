// <copyright file="HostClient.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Tray;

/// <summary>What HNMO answered to an action.</summary>
internal sealed record PostResult(bool Ok, int StatusCode, JsonElement? Body, string? Error);

/// <summary>The window's requests to HNMO on this computer.</summary>
internal sealed class HostClient(string root, TraySettings settings) : IDisposable
{
    private static readonly TimeSpan Read = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LongAction = TimeSpan.FromMinutes(10);
    private readonly HttpClient _http = new(new HttpClientHandler { UseProxy = false }) { Timeout = Timeout.InfiniteTimeSpan };

    public static TimeSpan LimitFor(string path) =>
        path.StartsWith("/api/control/backup", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/control/restore", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/control/shutdown", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith("/api/control/host-window/realm-enabled", StringComparison.OrdinalIgnoreCase)
            ? LongAction
            : TimeSpan.FromSeconds(60);

    public async Task<bool> IsHealthyAsync()
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            using var answer = await this._http.GetAsync(this.Address("/health"), limit.Token).ConfigureAwait(true);
            return answer.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>Reads the status, or why it can't be read.</summary>
    /// <returns>The summary, or the reason.</returns>
    public async Task<(JsonElement? Summary, string? Error)> SummaryAsync()
    {
        try
        {
            using var limit = new CancellationTokenSource(Read);
            using var request = this.Request(HttpMethod.Get, "/api/control/host-window/summary");
            using var answer = await this._http.SendAsync(request, limit.Token).ConfigureAwait(true);
            if (!answer.IsSuccessStatusCode)
            {
                return (null, TrayState.DescribeRequestFailure((int)answer.StatusCode, null, (int)Read.TotalSeconds, settings.Language, root));
            }

            using var doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(true));
            return (doc.RootElement.Clone(), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return (null, TrayState.DescribeRequestFailure(0, ex, (int)Read.TotalSeconds, settings.Language, root));
        }
    }

    public async Task<JsonElement?> GetAsync(string path, TimeSpan? time = null)
    {
        try
        {
            using var limit = new CancellationTokenSource(time ?? Read);
            using var request = this.Request(HttpMethod.Get, path);
            using var answer = await this._http.SendAsync(request, limit.Token).ConfigureAwait(true);
            if (!answer.IsSuccessStatusCode)
            {
                return null;
            }

            using var doc = JsonDocument.Parse(await answer.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(true));
            return doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            return null;
        }
    }

    public async Task<PostResult> PostAsync(string path, object body)
    {
        var time = LimitFor(path);
        try
        {
            using var limit = new CancellationTokenSource(time);
            using var request = this.Request(HttpMethod.Post, path);
            request.Content = JsonContent.Create(body);
            using var answer = await this._http.SendAsync(request, limit.Token).ConfigureAwait(true);
            var text = await answer.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(true);
            JsonElement? parsed = null;
            try
            {
                using var doc = JsonDocument.Parse(text);
                parsed = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                // An answer without JSON: its text is part of the message below.
            }

            return answer.IsSuccessStatusCode
                ? new PostResult(true, (int)answer.StatusCode, parsed, null)
                : new PostResult(false, (int)answer.StatusCode, parsed, TrayState.FormatControlError((int)answer.StatusCode, text, settings.Language));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return new PostResult(false, 0, null, TrayState.DescribeRequestFailure(0, ex, (int)time.TotalSeconds, settings.Language, root));
        }
    }

    public async Task<bool> DownloadAsync(string path, string target)
    {
        try
        {
            using var limit = new CancellationTokenSource(LongAction);
            using var request = this.Request(HttpMethod.Get, path);
            using var answer = await this._http.SendAsync(request, limit.Token).ConfigureAwait(true);
            if (!answer.IsSuccessStatusCode)
            {
                return false;
            }

            await File.WriteAllBytesAsync(target, await answer.Content.ReadAsByteArrayAsync(limit.Token).ConfigureAwait(true), limit.Token).ConfigureAwait(true);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void Dispose() => this._http.Dispose();

    private string Address(string path) => $"http://127.0.0.1:{TrayState.ReadPorts(root).WebPort}{path}";

    private HttpRequestMessage Request(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, this.Address(path));
        if (TrayState.ReadHostToken(root) is { Length: > 0 } token)
        {
            request.Headers.TryAddWithoutValidation("X-HNMO-Host-Token", token);
        }

        return request;
    }
}
