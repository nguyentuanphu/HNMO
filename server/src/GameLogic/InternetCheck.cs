// <copyright file="InternetCheck.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Text.Json.Nodes;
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
public sealed record InternetCheckItem(string Role, string? Season, int Port, InternetCheckState State, string En, string Vi, string? HelpEn = null, string? HelpVi = null);

/// <summary>The answer to one internet check.</summary>
/// <param name="Items">What was tried; empty when the check wasn't possible.</param>
/// <param name="ProblemEn">Why the check wasn't possible, in English.</param>
/// <param name="ProblemVi">Why the check wasn't possible, in Vietnamese.</param>
public sealed record InternetCheckResult(IReadOnlyList<InternetCheckItem> Items, string? ProblemEn = null, string? ProblemVi = null);

/// <summary>What the hub is asked to try: only public ports of HNMO on which this computer really listens.</summary>
/// <param name="Request">The part of the request which names the ports; <c>null</c> when there is nothing to try.</param>
/// <param name="Listening">The ports on which this computer listens.</param>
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
    /// <param name="listening">The ports on which this computer listens.</param>
    /// <returns>The plan.</returns>
    public static InternetCheckPlan Create(HostSettings settings, IEnumerable<int> listening)
    {
        var open = listening.ToHashSet();
        var notTested = new List<InternetCheckItem>();
        var listPort = settings.ConnectServerPort;
        var running = HnmoSeasonInstance.AllSeasons.Where(s => open.Contains(listPort + s.PortOffset)).ToList();
        if (listPort is < FirstClientPort or > LastListPort)
        {
            notTested.AddRange(running.Select(s => NotTestedPort("connect", s.Key, listPort + s.PortOffset)));
            return new InternetCheckPlan(null, open, notTested);
        }

        if (running.Count == 0)
        {
            return new InternetCheckPlan(null, open, notTested);
        }

        var request = new JsonObject
        {
            ["seasons"] = new JsonArray(running.Select(s => (JsonNode)s.Key).ToArray()),
            ["connectPort"] = listPort,
            ["includeClassicConnect"] = running.Any(s => open.Contains(FirstClientPort + s.PortOffset)),
        };

        // The hub tries the same game servers in every season; Read leaves out those which a season doesn't have.
        var gamePorts = Enumerable.Range(FirstGamePort, FirstChatPort - FirstGamePort).Where(p => running.Any(s => open.Contains(p + s.PortOffset))).ToList();
        if (gamePorts.Count > 0)
        {
            request["gamePorts"] = new JsonArray(gamePorts.Take(MaximumGameServers).Select(p => (JsonNode)p).ToArray());
        }

        notTested.AddRange(from port in gamePorts.Skip(MaximumGameServers)
                           from season in running
                           where open.Contains(port + season.PortOffset)
                           select NotTestedPort("game", season.Key, port + season.PortOffset));

        var chatPort = Enumerable.Range(FirstChatPort, LastChatPort - FirstChatPort + 1).FirstOrDefault(p => running.Any(s => open.Contains(p + s.PortOffset)));
        request["chatPort"] = chatPort == 0 ? null : JsonValue.Create(chatPort);

        var webPortKnown = settings.WebPort is 443 or 8443 or (>= 8080 and <= 8094);
        request["webPort"] = webPortKnown ? JsonValue.Create(settings.WebPort) : null;
        if (!webPortKnown)
        {
            notTested.Add(NotTestedPort("web", null, settings.WebPort));
        }

        if (HttpsWebsite(settings.PublicAddress) is { } website)
        {
            request["domain"] = website;
        }

        return new InternetCheckPlan(request, open, notTested);
    }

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
                || (role is "game" or "chat" or "classicConnect" && !this.Listening.Contains(port)))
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

    private static string? HttpsWebsite(string? address) =>
        Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.HostNameType == UriHostNameType.Dns
        && !uri.IsLoopback
            ? uri.GetLeftPart(UriPartial.Authority)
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
