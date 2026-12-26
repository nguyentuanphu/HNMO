// <copyright file="DeveloperHub.InternetCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>
/// Asks the hub to try this host's public ports from outside. The hub tries only the address the request comes from.
/// </summary>
public static partial class DeveloperHub
{
    // The hub answers within about nine seconds.
    private static readonly Lazy<HttpClient> InternetCheckClient = new(() => new HttpClient(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,

        // Through a proxy the hub would try the proxy's ports.
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.FromMinutes(1),
        ConnectCallback = ConnectOverIPv4FirstAsync,
    })
    {
        Timeout = TimeSpan.FromSeconds(25),
    });

    /// <summary>Asks the hub to try the ports.</summary>
    /// <param name="plan">What to try.</param>
    /// <param name="client">The client, for tests.</param>
    /// <returns>The result.</returns>
    public static async Task<InternetCheckResult> CheckFromInternetAsync(InternetCheckPlan plan, HttpClient? client = null)
    {
        if (!InternetCheckPlan.IsAllowed())
        {
            var isLinked = HostFeatureSource.Current()?.IsLinked ?? IsHostLinkedToHub().IsLinked;
            return InternetCheckPlan.OpenPortsLockedResult(isLinked);
        }

        var hub = Url;
        if (hub.Length == 0)
        {
            return Problem("The connection to the Hub is off on this server.", "Server này đã tắt kết nối tới Hub.");
        }

        if (ReadState().HostAccountLink is not { Payload.Length: > 0, Signature.Length: > 0 } link)
        {
            return Problem("This server is not linked to a Hub account yet.", "Máy chủ này chưa liên kết với tài khoản Hub.");
        }

        if (plan.Request is null)
        {
            return plan.NotTested.Count > 0
                ? new InternetCheckResult(plan.NotTested)
                : Problem("No season is running. Start a season first.", "Chưa có season nào chạy. Hãy khởi động một season trước.");
        }

        var request = plan.Request.DeepClone().AsObject();
        request["machine"] = string.IsNullOrEmpty(link.Machine) ? MachineId : link.Machine;
        request["receipt"] = new JsonObject { ["payload"] = link.Payload, ["signature"] = link.Signature };

        client ??= InternetCheckClient.Value;
        var (status, answer) = await AskAsync(client, hub, request).ConfigureAwait(false);
        InternetCheckItem? website = null;
        if (request.ContainsKey("domain") && Refusal(answer) is { Code: "invalid-domain" or "https-only" or "domain-target-forbidden" } refusal)
        {
            // The hub didn't open it, which says nothing about the website. The ports can still be tried.
            website = new InternetCheckItem("httpsRoot", null, 443, InternetCheckState.NotTested, refusal.En, refusal.Vi);
            request.Remove("domain");
            (status, answer) = await AskAsync(client, hub, request).ConfigureAwait(false);
        }

        if (status == HttpStatusCode.OK && plan.Read(answer) is { Count: > 0 } items)
        {
            return new InternetCheckResult([.. items, .. website is null ? [] : new[] { website }, .. plan.NotTested]);
        }

        return (status, Refusal(answer)) switch
        {
            (null, _) => Problem("The Hub can't be reached right now. Please check this computer's internet connection.", "Hiện không kết nối được Hub. Vui lòng kiểm tra kết nối Internet của máy này."),
            (HttpStatusCode.NotFound, _) => Problem("The Hub can't do this check yet.", "Hub chưa hỗ trợ kiểm tra này."),
            (_, { } reason) => Problem(reason.En, reason.Vi),
            _ => Problem("The Hub could not finish the check. Please try again later.", "Hub không hoàn thành được lần kiểm tra. Vui lòng thử lại sau."),
        };
    }

    private static InternetCheckResult Problem(string english, string vietnamese) => new([], english, vietnamese);

    private static (string Code, string En, string Vi)? Refusal(JsonNode? answer) =>
        answer is JsonObject root
        && InternetCheckPlan.Text(root, "error") is { } code
        && InternetCheckPlan.Text(root, "detailEn") is { } english
            ? (code, english, InternetCheckPlan.Text(root, "detailVi") ?? english)
            : null;

    private static async Task<(HttpStatusCode? Status, JsonNode? Answer)> AskAsync(HttpClient client, string hub, JsonObject request)
    {
        try
        {
            using var response = await client.PostAsJsonAsync($"{hub}/api/reachability", request).ConfigureAwait(false);
            try
            {
                return (response.StatusCode, JsonNode.Parse(await response.Content.ReadAsStringAsync().ConfigureAwait(false)));
            }
            catch (JsonException)
            {
                return (response.StatusCode, null);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            return (null, null);
        }
    }

    /// <summary>
    /// The hub tries the address from which it is asked. Players come over IPv4 nearly everywhere, and the hub can't reach
    /// every host over IPv6, so IPv4 is used when this computer has it.
    /// </summary>
    private static async ValueTask<Stream> ConnectOverIPv4FirstAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken).ConfigureAwait(false);
        Exception? failure = null;
        foreach (var address in addresses.OrderBy(a => a.AddressFamily == AddressFamily.InterNetwork ? 0 : 1))
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                limit.CancelAfter(TimeSpan.FromSeconds(5));
                await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), limit.Token).ConfigureAwait(false);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (Exception ex) when (ex is SocketException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                socket.Dispose();
                failure = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw new HttpRequestException("No address of the hub could be reached.", failure);
    }
}
