using System.Net.Http.Json;
using System.Text.Json;

namespace MuMain.Tools.InGameTests.Running;

/// <summary>Result of comparing the desktop client's bag, zen, and level against the server after a step.</summary>
internal sealed record ServerCheckResult(
    bool Checked,
    bool BagMatched,
    bool ZenMatched,
    bool LevelMatched,
    string? MismatchDetail,
    string? Error = null)
{
    public bool AllMatched => this.Checked && this.BagMatched && this.ZenMatched && this.LevelMatched && this.Error is null;
}

/// <summary>Snapshot of client-side bag, zen, level, and experience extracted from <c>state</c>.</summary>
internal sealed record ClientVitalSnapshot(
    int Level,
    long Zen,
    IReadOnlyList<string> BagItems,
    long Exp = 0);

/// <summary>Snapshot of server-side bag, zen, and level returned by <c>/api/website/account/live/state</c>.</summary>
internal sealed record ServerVitalSnapshot(
    int Level,
    long Zen,
    IReadOnlyList<string> BagItems);

/// <summary>
/// Compares the desktop client's in-memory bag, zen, and level against the running server's live state endpoint.
/// </summary>
internal static class ServerStateComparer
{
    /// <summary>Extracts level, zen, and sorted bag item names from a desktop client <c>state</c> JSON payload.</summary>
    public static ClientVitalSnapshot ExtractClientSnapshot(JsonElement clientState)
    {
        var level = clientState.TryGetProperty("level", out var lvlProp) && lvlProp.TryGetInt32(out var lvl)
            ? lvl
            : 0;

        long zen = 0;
        if (clientState.TryGetProperty("zen", out var zenProp) && zenProp.TryGetInt64(out var z))
        {
            zen = z;
        }
        else if (clientState.TryGetProperty("money", out var moneyProp) && moneyProp.TryGetInt64(out var m))
        {
            zen = m;
        }

        var items = new List<string>();
        if (clientState.TryGetProperty("inventory", out var invProp) && invProp.ValueKind == JsonValueKind.Array)
        {
            // De-duplicate multi-slot items by (slot, name) or unique item identity when present; otherwise group by name.
            var seenSlots = new HashSet<int>();
            foreach (var entry in invProp.EnumerateArray())
            {
                var name = entry.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                if (string.IsNullOrEmpty(name))
                {
                    continue;
                }

                if (entry.TryGetProperty("item_slot", out var slotProp) && slotProp.TryGetInt32(out var slot))
                {
                    if (seenSlots.Add(slot))
                    {
                        items.Add(name);
                    }
                }
                else
                {
                    items.Add(name);
                }
            }
        }

        items.Sort(StringComparer.OrdinalIgnoreCase);
        long exp = 0;
        if (clientState.TryGetProperty("exp", out var expProp) && expProp.TryGetInt64(out var e))
        {
            exp = e;
        }
        else if (clientState.TryGetProperty("experience", out var experienceProp) && experienceProp.TryGetInt64(out var ex))
        {
            exp = ex;
        }

        return new ClientVitalSnapshot(level, zen, items, exp);
    }

    /// <summary>Extracts level, zen, and sorted bag item names from a <c>/api/website/account/live/state</c> JSON payload.</summary>
    public static ServerVitalSnapshot ExtractServerSnapshot(JsonElement serverReply)
    {
        var character = serverReply.GetProperty("character");
        var level = character.TryGetProperty("level", out var lvlProp) && lvlProp.TryGetInt32(out var lvl)
            ? lvl
            : 0;
        var zen = character.TryGetProperty("currentZen", out var zenProp) && zenProp.TryGetInt64(out var z)
            ? z
            : 0;

        var items = new List<string>();
        if (serverReply.TryGetProperty("bag", out var bagProp)
            && bagProp.TryGetProperty("items", out var itemsProp)
            && itemsProp.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in itemsProp.EnumerateArray())
            {
                var name = entry.TryGetProperty("name", out var n) ? n.GetString() ?? string.Empty : string.Empty;
                if (!string.IsNullOrEmpty(name))
                {
                    items.Add(name);
                }
            }
        }

        items.Sort(StringComparer.OrdinalIgnoreCase);
        return new ServerVitalSnapshot(level, zen, items);
    }

    /// <summary>Compares client and server snapshots for bag, zen, and level.</summary>
    public static ServerCheckResult CompareSnapshots(ClientVitalSnapshot client, ServerVitalSnapshot server)
    {
        var levelMatched = client.Level == server.Level;
        var zenMatched = client.Zen == server.Zen;
        var bagMatched = client.BagItems.SequenceEqual(server.BagItems, StringComparer.OrdinalIgnoreCase);

        if (levelMatched && zenMatched && bagMatched)
        {
            return new ServerCheckResult(true, true, true, true, null);
        }

        var parts = new List<string>();
        if (!levelMatched)
        {
            parts.Add($"level client={client.Level} server={server.Level}");
        }

        if (!zenMatched)
        {
            parts.Add($"zen client={client.Zen} server={server.Zen}");
        }

        if (!bagMatched)
        {
            parts.Add($"bag client=[{string.Join(", ", client.BagItems)}] server=[{string.Join(", ", server.BagItems)}]");
        }

        return new ServerCheckResult(true, bagMatched, zenMatched, levelMatched, string.Join("; ", parts));
    }

    /// <summary>Queries the server's live state endpoint and compares bag, zen, and level with <paramref name="clientState"/>.</summary>
    public static async Task<ServerCheckResult> CompareWithServerAsync(
        HttpClient httpClient,
        string webBaseUrl,
        string loginName,
        string password,
        string characterName,
        JsonElement clientState,
        CancellationToken cancellationToken)
    {
        try
        {
            var url = $"{webBaseUrl.TrimEnd('/')}/api/website/account/live/state";
            using var response = await httpClient.PostAsJsonAsync(
                url,
                new { LoginName = loginName, Password = password, CharacterName = characterName },
                cancellationToken).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return new ServerCheckResult(
                    false,
                    false,
                    false,
                    false,
                    null,
                    $"HTTP {(int)response.StatusCode} from {url}");
            }

            using var doc = await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken: cancellationToken).ConfigureAwait(false);
            if (doc is null)
            {
                return new ServerCheckResult(false, false, false, false, null, "Empty server live state response");
            }

            var client = ExtractClientSnapshot(clientState);
            var server = ExtractServerSnapshot(doc.RootElement);
            return CompareSnapshots(client, server);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ServerCheckResult(false, false, false, false, null, ex.Message);
        }
    }
}
