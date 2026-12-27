// <copyright file="PasswordLoginHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs;

using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Requests a desktop login ticket using account name and password against a server website.
/// Mirrors the Windows launcher <c>i501</c> flow without persisting passwords outside Keychain.
/// </summary>
public static class PasswordLoginHelper
{
    /// <summary>
    /// Posts account credentials to <c>{baseUri}/portal/desktop-ticket</c> and returns a web ticket or localized failure.
    /// </summary>
    public static async Task<(bool Ok, string? LoginName, string? Ticket, string? ErrorMessage)> RequestDesktopTicketWithPasswordAsync(
        HttpClient httpClient,
        Uri baseUri,
        string loginName,
        string password,
        string serverId,
        string season,
        LauncherLanguage language,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(baseUri);

        try
        {
            var ticketUri = new Uri(baseUri, "portal/desktop-ticket");
            var ticketPayload = JsonSerializer.Serialize(new
            {
                loginName,
                password,
                serverId,
                season,
            });
            using var ticketReq = new HttpRequestMessage(HttpMethod.Post, ticketUri)
            {
                Content = new StringContent(ticketPayload, Encoding.UTF8, "application/json"),
            };

            using var ticketResp = await httpClient.SendAsync(ticketReq, cancellationToken).ConfigureAwait(false);
            var ticketBody = await ticketResp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!ticketResp.IsSuccessStatusCode)
            {
                return (false, null, null, MapPasswordLoginFailure(ticketResp.StatusCode, ticketBody, language));
            }

            using var doc = JsonDocument.Parse(ticketBody);
            var root = doc.RootElement;
            if (root.TryGetProperty("ticket", out var t) &&
                t.ValueKind == JsonValueKind.String &&
                !string.IsNullOrWhiteSpace(t.GetString()))
            {
                var returnedUser = root.TryGetProperty("loginName", out var ln) && ln.ValueKind == JsonValueKind.String
                    ? ln.GetString()
                    : null;
                return (true, returnedUser, t.GetString(), null);
            }

            return (false, null, null, LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", language));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return (false, null, null, null);
        }
        catch (Exception)
        {
            return (false, null, null, LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", language));
        }
    }

    /// <summary>
    /// Maps an HTTP error status and optional JSON body from <c>/portal/desktop-ticket</c> to a localized player message.
    /// </summary>
    public static string MapPasswordLoginFailure(HttpStatusCode statusCode, string? body, LauncherLanguage language)
    {
        if (statusCode == HttpStatusCode.TooManyRequests)
        {
            return LauncherLocalization.Get("PasswordLoginTooManyTries", language);
        }

        if (statusCode == HttpStatusCode.Unauthorized)
        {
            return LauncherLocalization.Get("PasswordLoginWrongCredentials", language);
        }

        if (statusCode == HttpStatusCode.BadRequest)
        {
            return LauncherLocalization.Get("PasswordLoginInvalidFields", language);
        }

        if (statusCode is HttpStatusCode.Forbidden or HttpStatusCode.Conflict)
        {
            var bridgeMessage = TryReadBridgeMessage(body, language);
            if (!string.IsNullOrWhiteSpace(bridgeMessage))
            {
                return bridgeMessage;
            }
        }

        return LauncherLocalization.Get("PasswordLoginWebsiteUnavailable", language);
    }

    /// <summary>
    /// Reads <c>messageVi</c>/<c>messageEn</c> from a JSON bridge error body when present.
    /// </summary>
    public static string? TryReadBridgeMessage(string? body, LauncherLanguage language)
    {
        if (string.IsNullOrWhiteSpace(body) || !body.TrimStart().StartsWith('{'))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            var primaryKey = language == LauncherLanguage.Vietnamese ? "messageVi" : "messageEn";
            if (root.TryGetProperty(primaryKey, out var msg) && msg.ValueKind == JsonValueKind.String)
            {
                return msg.GetString();
            }

            var fallbackKey = language == LauncherLanguage.Vietnamese ? "messageEn" : "messageVi";
            if (root.TryGetProperty(fallbackKey, out var fallback) && fallback.ValueKind == JsonValueKind.String)
            {
                return fallback.GetString();
            }
        }
        catch (JsonException)
        {
            // Ignore malformed JSON from error bodies.
        }

        return null;
    }
}
