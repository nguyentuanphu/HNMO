// <copyright file="InternetCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Net;
using System.Text.Json.Nodes;
using HNMO.Integrity;
using HNMO.Interfaces;

/// <summary>What the hub found out about one port or address.</summary>
public enum InternetCheckState
{
    /// <summary>It can be reached from the internet.</summary>
    Open,

    /// <summary>It can't be reached from the internet.</summary>
    Closed,

    /// <summary>It wasn't tried; that says nothing about the host's network.</summary>
    NotTested,
}

/// <summary>One line of the internet check.</summary>
/// <param name="Role">The hub's name of what was tried: web, connect, classicConnect, game, chat, httpsRoot or seasonsJson.</param>
/// <param name="Season">The season, if it belongs to one.</param>
/// <param name="Port">The port.</param>
/// <param name="State">The result.</param>
/// <param name="En">The result in English.</param>
/// <param name="Vi">The result in Vietnamese.</param>
/// <param name="HelpEn">What the host can do, in English.</param>
/// <param name="HelpVi">What the host can do, in Vietnamese.</param>
public sealed record InternetCheckItem(string Role, string? Season, int Port, InternetCheckState State, string En, string Vi, string? HelpEn = null, string? HelpVi = null)
{
    /// <summary>Gets a value indicating whether the port may stay closed: only the old Windows client of Classic uses it.</summary>
    public bool IsOptional => this.Role == "classicConnect";
}

/// <summary>The answer to one internet check.</summary>
/// <param name="Items">What was tried; empty when the check wasn't possible.</param>
/// <param name="ProblemEn">Why the check wasn't possible, in English.</param>
/// <param name="ProblemVi">Why the check wasn't possible, in Vietnamese.</param>
public sealed record InternetCheckResult(IReadOnlyList<InternetCheckItem> Items, string? ProblemEn = null, string? ProblemVi = null);

/// <summary>What the hub is asked to try: only public ports of HNMO on which this computer really listens.</summary>
/// <param name="Request">The part of the request which names the ports; <c>null</c> when there is nothing to try.</param>
/// <param name="Listening">The public ports on which this computer listens.</param>
/// <param name="NotTested">Ports which the hub can't try.</param>
public sealed record InternetCheckPlan(JsonObject? Request, IReadOnlySet<int> Listening, IReadOnlyList<InternetCheckItem> NotTested)
{
    // The hub's own limits: it refuses the whole check when a port lies outside of them.
    private const int MaximumGameServers = 6;
    private const int FirstClientPort = 44405;
    private const int LastListPort = 44499;
    private const int FirstGamePort = 45901;
    private const int FirstChatPort = 45980;
    private const int LastChatPort = 45999;

    /// <summary>Chooses what the hub is asked to try.</summary>
    /// <param name="settings">The host's settings.</param>
    /// <param name="listeners">The addresses and ports on which this computer listens.</param>
    /// <returns>The plan.</returns>
    public static InternetCheckPlan Create(HostSettings settings, IEnumerable<IPEndPoint> listeners)
    {
        var all = listeners.ToList();
        var open = all.Where(e => !IPAddress.IsLoopback(e.Address)).Select(e => e.Port).ToHashSet();
        open.Remove(settings.DatabasePort);
        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            open.Remove(settings.AdminPort + season.AdminPortOffset);
        }

        if (HnmoSeasonInstance.IsStandaloneSharedHostEnabled(settings))
        {
            open.Remove(settings.AdminPort + HnmoSeasonInstance.SplitSeasonSixAdminPortOffset);
        }

        var notTested = new List<InternetCheckItem>();
        var listPort = settings.ConnectServerPort;
        var gameBases = Enumerable.Range(FirstGamePort, FirstChatPort - FirstGamePort).ToList();
        var chatBases = Enumerable.Range(FirstChatPort, LastChatPort - FirstChatPort + 1).ToList();
        bool Listens(HnmoSeasonInstance.SeasonDescriptor season, int port) => open.Contains(port + season.PortOffset);
        var running = HnmoSeasonInstance.AllSeasons.Where(s => Listens(s, listPort) || gameBases.Any(p => Listens(s, p))).ToList();
        if (running.Count == 0)
        {
            return new InternetCheckPlan(null, open, notTested);
        }

        var canAsk = listPort is >= FirstClientPort and <= LastListPort;

        // The hub tries the same ports in every season; Read leaves out those which a season doesn't have.
        var askedGames = gameBases.Where(p => running.Any(s => Listens(s, p))).Take(canAsk ? MaximumGameServers : 0).ToList();
        var askedChat = canAsk ? chatBases.FirstOrDefault(p => running.Any(s => Listens(s, p))) : 0;
        foreach (var season in running)
        {
            if (!Listens(season, listPort))
            {
                notTested.Add(new InternetCheckItem(
                    "connect",
                    season.Key,
                    listPort + season.PortOffset,
                    InternetCheckState.NotTested,
                    "The season doesn't use this port at the moment.",
                    "Season này hiện không dùng cổng này.",
                    "If you changed the port in the settings, restart HNMO.",
                    "Nếu bạn vừa đổi cổng trong cài đặt, hãy khởi động lại HNMO."));
            }
            else if (!canAsk)
            {
                notTested.Add(NotTestedPort("connect", season.Key, listPort + season.PortOffset));
            }

            AddOthers("game", season, gameBases, askedGames.Contains);
            AddOthers("chat", season, chatBases, p => p == askedChat);
        }

        var webPort = AskedWebPort(settings.WebPort, canAsk, all, open, notTested);
        if (!canAsk)
        {
            return new InternetCheckPlan(null, open, notTested);
        }

        var request = new JsonObject
        {
            ["seasons"] = new JsonArray(running.Select(s => (JsonNode)s.Key).ToArray()),
            ["connectPort"] = listPort,
            ["includeClassicConnect"] = running.Any(s => Listens(s, FirstClientPort)),
            ["chatPort"] = askedChat == 0 ? null : JsonValue.Create(askedChat),
            ["webPort"] = webPort is { } web ? JsonValue.Create(web) : null,
        };
        if (askedGames.Count > 0)
        {
            request["gamePorts"] = new JsonArray(askedGames.Select(p => (JsonNode)p).ToArray());
        }

        if (HttpsWebsite(settings.PublicAddress) is { } website)
        {
            request["domain"] = website;
        }

        return new InternetCheckPlan(request, open, notTested);

        void AddOthers(string role, HnmoSeasonInstance.SeasonDescriptor season, List<int> bases, Func<int, bool> isAsked)
        {
            var used = bases.Where(p => Listens(season, p)).ToList();
            notTested.AddRange(used.Where(p => !isAsked(p)).Select(p => NotTestedPort(role, season.Key, p + season.PortOffset)));
            if (used.Count == 0)
            {
                notTested.Add(new InternetCheckItem(
                    role,
                    season.Key,
                    0,
                    InternetCheckState.NotTested,
                    "No port was found in HNMO's usual range, so the Hub can't test it.",
                    "Không thấy cổng nào trong dải cổng thường dùng của HNMO nên Hub không kiểm tra được."));
            }
        }
    }

    /// <summary>Gets whether checking ports from the internet is allowed under <see cref="HostFeatureKeys.OpenPorts"/>.</summary>
    /// <returns><see langword="true"/> when allowed; otherwise <see langword="false"/>.</returns>
    public static bool IsAllowed() => HostFeatureSource.IsAllowed(HostFeatureKeys.OpenPorts);

    /// <summary>Returns the localized refusal result when <see cref="HostFeatureKeys.OpenPorts"/> is locked.</summary>
    /// <param name="isLinked">Whether the host is linked to a Hub account.</param>
    /// <returns>The localized <see cref="InternetCheckResult"/>.</returns>
    public static InternetCheckResult OpenPortsLockedResult(bool isLinked) => isLinked
        ? new([],
            "Checking from the internet is off for this server because opening ports in the router is turned off.",
            "Kiểm tra từ Internet đang tắt cho máy chủ này vì chức năng mở cổng trên router đang tắt.")
        : new([],
            "Checking ports from the internet needs a Google account. Sign in with Google on the Host profile page.",
            "Cần đăng nhập Google để kiểm tra cổng từ Internet. Hãy đăng nhập ở trang Hồ sơ máy chủ.");

    /// <summary>Reads the hub's answer.</summary>
    /// <param name="answer">The answer.</param>
    /// <returns>The lines; ports on which this computer doesn't listen are left out.</returns>
    public IReadOnlyList<InternetCheckItem> Read(JsonNode? answer)
    {
        var result = new List<InternetCheckItem>();
        if (answer is not JsonObject root || root["items"] is not JsonArray items)
        {
            return result;
        }

        foreach (var item in items.OfType<JsonObject>())
        {
            if (Text(item, "role") is not { } role || item["port"] is not JsonValue number || !number.TryGetValue(out int port)
                || (role is "web" or "connect" or "classicConnect" or "game" or "chat" && !this.Listening.Contains(port)))
            {
                continue;
            }

            var state = Text(item, "status") switch
            {
                "pass" => InternetCheckState.Open,
                "fail" => InternetCheckState.Closed,
                _ => InternetCheckState.NotTested,
            };
            var english = Text(item, "detailEn") ?? string.Empty;
            result.Add(new InternetCheckItem(role, Text(item, "realm"), port, state, english, Text(item, "detailVi") ?? english, Text(item, "remediationEn"), Text(item, "remediationVi")));
        }

        return result;
    }

    /// <summary>Gets a text of a hub answer.</summary>
    /// <param name="item">The object.</param>
    /// <param name="name">The property.</param>
    /// <returns>The text; <c>null</c> if it isn't one.</returns>
    internal static string? Text(JsonObject item, string name) =>
        item[name] is JsonValue value && value.TryGetValue(out string? text) && !string.IsNullOrWhiteSpace(text) ? text : null;

    private static int? AskedWebPort(int port, bool canAsk, List<IPEndPoint> all, HashSet<int> open, List<InternetCheckItem> notTested)
    {
        if (!open.Contains(port))
        {
            var here = all.Any(e => e.Port == port);
            notTested.Add(new InternetCheckItem(
                "web",
                null,
                port,
                InternetCheckState.NotTested,
                here ? "The web game listens only on this computer, for your own web server or tunnel." : "HNMO doesn't use this port at the moment.",
                here ? "Game web chỉ nhận kết nối trên máy này, dành cho web server hoặc tunnel của bạn." : "HNMO hiện không dùng cổng này.",
                here ? "Open your website on a phone with mobile data (Wi-Fi off)." : "If you changed the port in the settings, restart HNMO.",
                here ? "Hãy mở website của bạn trên điện thoại bằng dữ liệu di động (tắt Wi-Fi)." : "Nếu bạn vừa đổi cổng trong cài đặt, hãy khởi động lại HNMO."));
            return null;
        }

        if (canAsk && port is 443 or 8443 or (>= 8080 and <= 8094))
        {
            return port;
        }

        notTested.Add(NotTestedPort("web", null, port));
        return null;
    }

    // The hub opens a website only at the usual https port. A user name and password never leave this computer.
    private static string? HttpsWebsite(string? address) =>
        Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.HostNameType == UriHostNameType.Dns
        && uri.IsDefaultPort
        && uri.UserInfo.Length == 0
        && !uri.IsLoopback
            ? $"https://{uri.IdnHost}"
            : null;

    private static InternetCheckItem NotTestedPort(string role, string? season, int port) => new(
        role,
        season,
        port,
        InternetCheckState.NotTested,
        $"The Hub can't test port {port}.",
        $"Hub không kiểm tra được cổng {port}.",
        "Ask a friend outside your network to try it.",
        "Hãy nhờ bạn bè ở ngoài mạng của bạn thử.");
}
