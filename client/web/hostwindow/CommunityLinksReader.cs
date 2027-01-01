// <copyright file="CommunityLinksReader.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.HostWindow;

using System.Text.Json;

/// <summary>An enabled community button (Discord or Zalo) read from <c>save/hub-community-links.json</c>.</summary>
/// <param name="Kind"><c>discord</c> or <c>zalo</c>.</param>
/// <param name="Url">Validated HTTP(S) target URL.</param>
/// <param name="LabelEn">English button label.</param>
/// <param name="LabelVi">Vietnamese button label.</param>
internal sealed record HostCommunityLink(string Kind, string Url, string LabelEn, string LabelVi);

/// <summary>
/// Reads Discord and Zalo buttons from <c>save/hub-community-links.json</c>.
/// Supports both the wrapped cache envelope (<c>{ "config": { ... } }</c>) and a bare config object.
/// Missing file, disabled master switch, disabled entry, or invalid URL yields no button.
/// </summary>
internal static class CommunityLinksReader
{
    public static IReadOnlyList<HostCommunityLink> Read(string root)
    {
        if (string.IsNullOrWhiteSpace(root))
        {
            return [];
        }

        string path = Path.Combine(root, "save", "hub-community-links.json");
        if (!File.Exists(path))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            return Parse(doc.RootElement);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return [];
        }
    }

    internal static IReadOnlyList<HostCommunityLink> Parse(JsonElement rootElement)
    {
        if (rootElement.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var config = rootElement.TryGetProperty("config", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object
            ? wrapped
            : rootElement;

        if (!config.TryGetProperty("masterEnabled", out var master) || master.ValueKind != JsonValueKind.True)
        {
            return [];
        }

        if (!config.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var items = new List<(int Order, HostCommunityLink Link)>();
        foreach (var entry in links.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!entry.TryGetProperty("enabled", out var enabled) || enabled.ValueKind != JsonValueKind.True)
            {
                continue;
            }

            string? kind = entry.TryGetProperty("kind", out var k) && k.ValueKind == JsonValueKind.String
                ? k.GetString()?.Trim().ToLowerInvariant()
                : null;
            if (kind is not ("discord" or "zalo"))
            {
                continue;
            }

            string? url = entry.TryGetProperty("url", out var u) && u.ValueKind == JsonValueKind.String
                ? u.GetString()?.Trim()
                : null;
            if (string.IsNullOrWhiteSpace(url)
                || !Uri.TryCreate(url, UriKind.Absolute, out var parsed)
                || parsed.Scheme is not ("https" or "http"))
            {
                continue;
            }

            string fallback = kind == "discord" ? "Discord" : "Zalo";
            string labelEn = fallback;
            string labelVi = fallback;
            if (entry.TryGetProperty("label", out var label) && label.ValueKind == JsonValueKind.Object)
            {
                if (label.TryGetProperty("en", out var en) && en.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(en.GetString()))
                {
                    labelEn = en.GetString()!.Trim();
                }

                if (label.TryGetProperty("vi", out var vi) && vi.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(vi.GetString()))
                {
                    labelVi = vi.GetString()!.Trim();
                }
            }

            int order = entry.TryGetProperty("order", out var o) && o.ValueKind == JsonValueKind.Number && o.TryGetInt32(out var ord)
                ? ord
                : 100;
            items.Add((order, new HostCommunityLink(kind, parsed.AbsoluteUri, labelEn, labelVi)));
        }

        return items
            .OrderBy(i => i.Order)
            .GroupBy(i => i.Link.Kind, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First().Link)
            .ToArray();
    }
}
