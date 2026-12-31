// <copyright file="HostLauncherSessionRecovery.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace HNMO.Web;

/// <summary>Result of executing a Host Launcher control request with automatic 403 token/cookie recovery.</summary>
internal sealed record HostControlCallResult(
    int StatusCode,
    bool TokenRefreshed,
    string? ErrorEn = null,
    string? ErrorVi = null)
{
    public bool Succeeded => this.StatusCode is >= 200 and < 300;
}

/// <summary>
/// Eliminates <c>Thao tác thất bại (HTTP 403)</c> when the server restarts or rotates <c>host-setup.token</c>
/// by re-reading the current token, re-claiming the loopback session cookie once, and retrying.
/// </summary>
internal static class HostLauncherSessionRecovery
{
    /// <summary>Reads the latest non-empty <c>host-setup.token</c> from <paramref name="dataOrSaveDir"/>.</summary>
    public static string? ReadLatestHostToken(string dataOrSaveDir)
    {
        if (string.IsNullOrWhiteSpace(dataOrSaveDir))
        {
            return null;
        }

        string tokenPath = Path.Combine(dataOrSaveDir, "host-setup.token");
        if (!File.Exists(tokenPath))
        {
            return null;
        }

        string token = File.ReadAllText(tokenPath).Trim();
        return string.IsNullOrEmpty(token) ? null : token;
    }

    /// <summary>
    /// Executes <paramref name="sendRequestAsync"/>; if it returns HTTP 401/403, refreshes the host token
    /// via <paramref name="claimSessionAsync"/> and retries exactly once.
    /// </summary>
    public static async Task<HostControlCallResult> ExecuteWith403RecoveryAsync(
        string dataOrSaveDir,
        string? currentToken,
        Func<string?, CancellationToken, Task<int>> sendRequestAsync,
        Func<string, CancellationToken, Task<bool>> claimSessionAsync,
        CancellationToken cancellationToken = default)
    {
        int firstStatus = await sendRequestAsync(currentToken, cancellationToken).ConfigureAwait(false);
        if (firstStatus is >= 200 and < 300)
        {
            return new HostControlCallResult(firstStatus, TokenRefreshed: false);
        }

        if (firstStatus is not (401 or 403))
        {
            return new HostControlCallResult(
                firstStatus,
                TokenRefreshed: false,
                $"Operation failed (HTTP {firstStatus}).",
                $"Thao tác thất bại (HTTP {firstStatus}).");
        }

        string? freshToken = ReadLatestHostToken(dataOrSaveDir) ?? currentToken;
        if (string.IsNullOrWhiteSpace(freshToken))
        {
            return new HostControlCallResult(
                403,
                TokenRefreshed: false,
                "Host session expired and host-setup.token could not be read. Restart HNMO Server.",
                "Phiên điều khiển đã hết hạn và không đọc được host-setup.token. Hãy khởi động lại HNMO Server.");
        }

        bool claimed = await claimSessionAsync(freshToken, cancellationToken).ConfigureAwait(false);
        if (!claimed)
        {
            return new HostControlCallResult(
                403,
                TokenRefreshed: false,
                "Could not refresh host session (HTTP 403). Restart HNMO Server.",
                "Không thể làm mới phiên điều khiển (HTTP 403). Hãy khởi động lại HNMO Server.");
        }

        int retryStatus = await sendRequestAsync(freshToken, cancellationToken).ConfigureAwait(false);
        if (retryStatus is >= 200 and < 300)
        {
            return new HostControlCallResult(retryStatus, TokenRefreshed: true);
        }

        return new HostControlCallResult(
            retryStatus,
            TokenRefreshed: true,
            $"Operation still failed after session refresh (HTTP {retryStatus}).",
            $"Thao tác vẫn thất bại sau khi làm mới phiên (HTTP {retryStatus}).");
    }
}
